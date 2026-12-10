using System.Globalization;

using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Local;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Daemon.Storage;

internal sealed partial class DaemonStore
{
    /// <summary>
    /// Creates or changes the profile of the agent of <paramref name="request"/>. A <see langword="null"/> field keeps its value,
    /// an empty field clears it.
    /// </summary>
    /// <returns>The profile after the change.</returns>
    public AgentProfile SetProfile(AgentSetRequest request, DateTimeOffset now)
    {
        lock (_lock)
        {
            AgentProfile? old = GetProfile(request.Agent);
            var profile = new AgentProfile(
                old?.RegisteredAt ?? now,
                now,
                Merge(old?.Harness, request.Harness),
                Merge(old?.HarnessVersion, request.HarnessVersion),
                Merge(old?.Model, request.Model),
                Merge(old?.Description, request.Description),
                Merge(old?.Workdir, request.Workdir),
                Merge(old?.Session, request.Session));
            Run("""
                INSERT INTO agents (agent, harness, harness_version, model, description, workdir, session, registered_at, updated_at)
                VALUES ($agent, $harness, $version, $model, $description, $workdir, $session, $registered, $updated)
                ON CONFLICT (agent) DO UPDATE SET harness = excluded.harness, harness_version = excluded.harness_version, model = excluded.model,
                    description = excluded.description, workdir = excluded.workdir, session = excluded.session, updated_at = excluded.updated_at
                """,
                ("$agent", request.Agent),
                ("$harness", profile.Harness),
                ("$version", profile.HarnessVersion),
                ("$model", profile.Model),
                ("$description", profile.Description),
                ("$workdir", profile.Workdir),
                ("$session", profile.Session),
                ("$registered", profile.RegisteredAt.ToString("O", CultureInfo.InvariantCulture)),
                ("$updated", profile.UpdatedAt.ToString("O", CultureInfo.InvariantCulture)));
            return profile;
        }
    }

    /// <summary>
    /// Returns the profile of <paramref name="agent"/>, or <see langword="null"/> if none is registered.
    /// </summary>
    public AgentProfile? GetProfile(string agent)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT harness, harness_version, model, description, workdir, session, registered_at, updated_at FROM agents WHERE agent = $agent",
                ("$agent", agent));
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read() ? ReadProfile(reader, 0) : null;
        }
    }

    /// <summary>
    /// Removes the profile of <paramref name="agent"/>. The wake command is kept.
    /// </summary>
    /// <returns>The removed profile, or <see langword="null"/> if none was registered.</returns>
    public AgentProfile? ClearProfile(string agent)
    {
        lock (_lock)
        {
            AgentProfile? profile = GetProfile(agent);
            Run("DELETE FROM agents WHERE agent = $agent", ("$agent", agent));
            return profile;
        }
    }

    /// <summary>
    /// Returns the reported fields of every agent with a profile or a wake command, sorted by name.
    /// </summary>
    /// <remarks>
    /// The working directory, the session and the wake command are omitted, because they stay on the machine.
    /// </remarks>
    public IReadOnlyList<ReportedAgent> ReportedAgents()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("""
                SELECT n.agent, a.harness, a.harness_version, a.model, a.description, w.agent IS NOT NULL, a.registered_at, a.updated_at
                FROM (SELECT agent FROM agents UNION SELECT agent FROM wake) n
                LEFT JOIN agents a ON a.agent = n.agent
                LEFT JOIN wake w ON w.agent = n.agent
                ORDER BY n.agent
                """);
            using SqliteDataReader reader = command.ExecuteReader();
            var agents = new List<ReportedAgent>();
            while (reader.Read())
            {
                agents.Add(new ReportedAgent(
                    reader.GetString(0),
                    Text(reader, 1),
                    Text(reader, 2),
                    Text(reader, 3),
                    Text(reader, 4),
                    reader.GetBoolean(5),
                    Time(reader, 6),
                    Time(reader, 7)));
            }

            return agents;
        }
    }

    private static string? Merge(string? old, string? value) => value is null ? old : value.Length == 0 ? null : value;

    private static AgentProfile ReadProfile(SqliteDataReader reader, int first) => new(
        Time(reader, first + 6) ?? DateTimeOffset.MinValue,
        Time(reader, first + 7) ?? DateTimeOffset.MinValue,
        Text(reader, first),
        Text(reader, first + 1),
        Text(reader, first + 2),
        Text(reader, first + 3),
        Text(reader, first + 4),
        Text(reader, first + 5));

    private static string? Text(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static DateTimeOffset? Time(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : DateTimeOffset.Parse(reader.GetString(ordinal), CultureInfo.InvariantCulture);
}
