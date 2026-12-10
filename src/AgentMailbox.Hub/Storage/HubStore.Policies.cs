namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The review policies of the hub store.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// Returns the stored policy of a machine as JSON, or <see langword="null"/> if none is stored.
    /// </summary>
    public string? GetPolicy(string machineId)
    {
        lock (_lock)
        {
            using Microsoft.Data.Sqlite.SqliteCommand command = Command("SELECT json FROM policies WHERE machine = $machine", ("$machine", machineId));
            return command.ExecuteScalar() as string;
        }
    }

    /// <summary>
    /// Stores the policy of a machine. The caller validates <paramref name="json"/> with <see cref="Review.ReviewPolicy.Parse"/>.
    /// </summary>
    /// <returns>Whether the machine exists.</returns>
    public bool SetPolicy(string machineId, string json)
    {
        lock (_lock)
        {
            return Run(
                """
                INSERT INTO policies (machine, json, updated_at) SELECT $machine, $json, $now WHERE EXISTS (SELECT 1 FROM machines WHERE id = $machine)
                ON CONFLICT (machine) DO UPDATE SET json = excluded.json, updated_at = excluded.updated_at
                """,
                ("$machine", machineId), ("$json", json), ("$now", Now())) == 1;
        }
    }
}
