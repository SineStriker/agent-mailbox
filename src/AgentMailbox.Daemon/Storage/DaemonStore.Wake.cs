using System.Globalization;
using System.Text.Json;

using AgentMailbox.Protocol.Local;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Daemon.Storage;

internal sealed partial class DaemonStore
{
    /// <summary>
    /// Registers the wake command of <paramref name="agent"/> and replaces a previous registration.
    /// </summary>
    public void SetWake(string agent, WakeCommand command)
    {
        lock (_lock)
        {
            Run("""
                INSERT INTO wake (agent, arguments, working_directory, registered_at) VALUES ($agent, $arguments, $directory, $at)
                ON CONFLICT (agent) DO UPDATE SET arguments = excluded.arguments, working_directory = excluded.working_directory, registered_at = excluded.registered_at
                """,
                ("$agent", agent),
                ("$arguments", JsonSerializer.Serialize(command.Arguments.ToArray(), WakeJsonContext.Default.StringArray)),
                ("$directory", command.WorkingDirectory),
                ("$at", command.RegisteredAt.ToString("O", CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>
    /// Returns the wake command of <paramref name="agent"/>, or <see langword="null"/> if none is registered.
    /// </summary>
    public WakeCommand? GetWake(string agent)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT arguments, working_directory, registered_at FROM wake WHERE agent = $agent", ("$agent", agent));
            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            string[] arguments = JsonSerializer.Deserialize(reader.GetString(0), WakeJsonContext.Default.StringArray) ?? [];
            return new WakeCommand(arguments, reader.GetString(1), DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// Removes the wake command of <paramref name="agent"/>.
    /// </summary>
    /// <returns>The removed command, or <see langword="null"/> if none was registered.</returns>
    public WakeCommand? ClearWake(string agent)
    {
        lock (_lock)
        {
            WakeCommand? command = GetWake(agent);
            Run("DELETE FROM wake WHERE agent = $agent", ("$agent", agent));
            return command;
        }
    }

    /// <summary>
    /// Returns the number of unread messages of <paramref name="agent"/>.
    /// </summary>
    public int UnreadCount(string agent)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT COUNT(*) FROM inbox WHERE agent = $agent AND read = 0", ("$agent", agent));
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }
}
