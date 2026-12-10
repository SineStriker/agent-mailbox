using System.Globalization;
using System.Text.Json;

using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Serialization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The reported machine information and the visibility grants, see <c>docs/Design.md</c> section 4.2.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// Saves the latest report of <paramref name="machineId"/> and replaces the previous one.
    /// </summary>
    public void SaveMachineInfo(string machineId, MachineInfo info)
    {
        lock (_lock)
        {
            Run("""
                INSERT INTO machine_info (machine, json, reported_at) VALUES ($machine, $json, $now)
                ON CONFLICT (machine) DO UPDATE SET json = excluded.json, reported_at = excluded.reported_at
                """,
                ("$machine", machineId), ("$json", JsonSerializer.Serialize(info, ProtocolJsonContext.Default.MachineInfo)), ("$now", Now()));
        }
    }

    /// <summary>
    /// Returns the latest report of <paramref name="machineId"/> and its time, or <see langword="null"/> if the machine never reported.
    /// </summary>
    public (MachineInfo Info, DateTimeOffset ReportedAt)? FindMachineInfo(string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT json, reported_at FROM machine_info WHERE machine = $machine", ("$machine", machineId));
            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read() || JsonSerializer.Deserialize(reader.GetString(0), ProtocolJsonContext.Default.MachineInfo) is not { } info)
            {
                return null;
            }

            return (info, DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// Returns the machines that the owners of <paramref name="machineId"/> allow to see it, in ascending order.
    /// </summary>
    public IReadOnlyList<string> Viewers(string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT viewer FROM machine_viewers WHERE machine = $machine ORDER BY viewer", ("$machine", machineId));
            return ReadStrings(command);
        }
    }

    /// <summary>
    /// Replaces the machines that may see <paramref name="machineId"/>.
    /// </summary>
    /// <returns>The machines of <paramref name="viewers"/> that are not registered. Nothing is changed if any exists.</returns>
    public IReadOnlyList<string> SetViewers(string machineId, IEnumerable<string> viewers)
    {
        lock (_lock)
        {
            string[] distinct = [.. viewers.Distinct(StringComparer.Ordinal).Where(v => v != machineId)];
            IReadOnlyList<string> unknown = FindUnknownMachines(distinct);
            if (unknown.Count > 0)
            {
                return unknown;
            }

            using SqliteTransaction transaction = _connection.BeginTransaction();
            Run("DELETE FROM machine_viewers WHERE machine = $machine", ("$machine", machineId));
            foreach (string viewer in distinct)
            {
                Run("INSERT INTO machine_viewers (machine, viewer) VALUES ($machine, $viewer)", ("$machine", machineId), ("$viewer", viewer));
            }

            transaction.Commit();
            return [];
        }
    }

    /// <summary>
    /// Returns the machines that <paramref name="viewerId"/> may see, in ascending order: the machine itself, the machines with
    /// a common owner, and the machines whose owners granted it.
    /// </summary>
    public IReadOnlyList<string> VisibleMachines(string viewerId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("""
                SELECT id FROM machines WHERE id = $viewer
                UNION SELECT a.machine FROM owners a JOIN owners b ON a.user_name = b.user_name WHERE b.machine = $viewer
                UNION SELECT machine FROM machine_viewers WHERE viewer = $viewer
                ORDER BY 1
                """,
                ("$viewer", viewerId));
            return ReadStrings(command);
        }
    }

    /// <summary>
    /// Returns, for each agent of <paramref name="machineId"/>, the latest time at which it submitted a message or marked one read.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset> LastActive(string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("""
                SELECT address, MAX(at) FROM (
                    SELECT sender AS address, submitted_at AS at FROM messages WHERE sender_machine = $machine
                    UNION ALL SELECT recipient, updated_at FROM recipients WHERE machine = $machine AND status = 'read'
                ) GROUP BY address
                """,
                ("$machine", machineId));
            using SqliteDataReader reader = command.ExecuteReader();
            var result = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
            while (reader.Read())
            {
                string address = reader.GetString(0);
                int at = address.IndexOf('@', StringComparison.Ordinal);
                if (at > 0)
                {
                    result[address[..at]] = DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture);
                }
            }

            return result;
        }
    }
}
