using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The users and machine owners of the hub store.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// Adds a user with the stored password form <paramref name="passwordHash"/>. The first user of the hub becomes the root.
    /// </summary>
    /// <returns>Whether the user was added. Returns <see langword="false"/> if the name exists.</returns>
    public bool AddUser(string userName, string passwordHash)
    {
        lock (_lock)
        {
            return Run(
                $"""
                INSERT OR IGNORE INTO users (name, password_hash, created_at, role)
                VALUES ($name, $hash, $now, CASE WHEN EXISTS (SELECT 1 FROM users) THEN '{UserRole.User}' ELSE '{UserRole.Root}' END)
                """,
                ("$name", userName), ("$hash", passwordHash), ("$now", Now())) == 1;
        }
    }

    /// <summary>
    /// Replaces the stored password form of a user.
    /// </summary>
    /// <returns>Whether the user exists.</returns>
    public bool SetPassword(string userName, string passwordHash)
    {
        lock (_lock)
        {
            return Run("UPDATE users SET password_hash = $hash WHERE name = $name", ("$name", userName), ("$hash", passwordHash)) == 1;
        }
    }

    /// <summary>
    /// Removes a user and the ownerships of the user. The root is never removed.
    /// </summary>
    /// <returns>Whether the user was removed. Returns <see langword="false"/> if the user does not exist or is the root.</returns>
    public bool RemoveUser(string userName)
    {
        lock (_lock)
        {
            // The root is removed only after a transfer, therefore the hub keeps exactly one root.
            return Run($"DELETE FROM users WHERE name = $name AND role <> '{UserRole.Root}'", ("$name", userName)) == 1;
        }
    }

    /// <summary>
    /// Returns the user names in ascending order.
    /// </summary>
    public IReadOnlyList<string> ListUsers()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT name FROM users ORDER BY name");
            return ReadStrings(command);
        }
    }

    /// <summary>
    /// Returns the stored password form of a user, or <see langword="null"/> if the user does not exist or is disabled.
    /// </summary>
    /// <remarks>
    /// Every password check and every session check reads the hash here, therefore a disabled user can neither log in
    /// nor confirm a review action, and the sessions of the user end.
    /// </remarks>
    public string? FindPasswordHash(string userName)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT password_hash FROM users WHERE name = $name AND enabled = 1", ("$name", userName));
            return command.ExecuteScalar() as string;
        }
    }

    /// <summary>
    /// Replaces the display name, the group and the note of a user.
    /// </summary>
    /// <returns>Whether the user exists.</returns>
    public bool SetProfile(string userName, string displayName, string group, string note)
    {
        lock (_lock)
        {
            return Run(
                "UPDATE users SET display_name = $display, group_name = $group, note = $note WHERE name = $name",
                ("$name", userName), ("$display", displayName), ("$group", group), ("$note", note)) == 1;
        }
    }

    /// <summary>
    /// Replaces the display name of a user.
    /// </summary>
    /// <returns>Whether the user exists.</returns>
    public bool SetDisplayName(string userName, string displayName)
    {
        lock (_lock)
        {
            return Run("UPDATE users SET display_name = $display WHERE name = $name", ("$name", userName), ("$display", displayName)) == 1;
        }
    }

    /// <summary>
    /// Enables or disables a user. Disabling also removes the console sessions of the user.
    /// </summary>
    /// <returns>Whether the user exists.</returns>
    public bool SetEnabled(string userName, bool enabled)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            bool exists = Run("UPDATE users SET enabled = $enabled WHERE name = $name", ("$name", userName), ("$enabled", enabled ? "1" : "0")) == 1;
            if (exists && !enabled)
            {
                Run("DELETE FROM console_sessions WHERE user = $name", ("$name", userName));
            }

            transaction.Commit();
            return exists;
        }
    }

    /// <summary>
    /// Returns a user, or <see langword="null"/> if the user does not exist.
    /// </summary>
    public StoredUser? FindUser(string userName) => ReadUsers("WHERE name = $name", ("$name", userName)).FirstOrDefault();

    /// <summary>
    /// Makes <paramref name="userName"/> an owner of <paramref name="machineId"/>.
    /// </summary>
    /// <returns>Whether the ownership was added. Returns <see langword="false"/> if it exists, or the machine or the user does not exist.</returns>
    public bool AddOwner(string machineId, string userName)
    {
        lock (_lock)
        {
            return Run(
                """
                INSERT OR IGNORE INTO owners (machine, user_name)
                SELECT $machine, $user WHERE EXISTS (SELECT 1 FROM machines WHERE id = $machine) AND EXISTS (SELECT 1 FROM users WHERE name = $user)
                """,
                ("$machine", machineId), ("$user", userName)) == 1;
        }
    }

    /// <summary>
    /// Removes an ownership.
    /// </summary>
    /// <returns>Whether the ownership existed.</returns>
    public bool RemoveOwner(string machineId, string userName)
    {
        lock (_lock)
        {
            return Run("DELETE FROM owners WHERE machine = $machine AND user_name = $user", ("$machine", machineId), ("$user", userName)) == 1;
        }
    }

    /// <summary>
    /// Returns the ownerships, optionally of one machine, ordered by machine and user.
    /// </summary>
    public IReadOnlyList<(string Machine, string User)> ListOwners(string? machineId = null)
    {
        lock (_lock)
        {
            using SqliteCommand command = machineId is null
                ? Command("SELECT machine, user_name FROM owners ORDER BY machine, user_name")
                : Command("SELECT machine, user_name FROM owners WHERE machine = $machine ORDER BY user_name", ("$machine", machineId));
            using SqliteDataReader reader = command.ExecuteReader();
            var owners = new List<(string, string)>();
            while (reader.Read())
            {
                owners.Add((reader.GetString(0), reader.GetString(1)));
            }

            return owners;
        }
    }

    /// <summary>
    /// Returns the machines that <paramref name="userName"/> owns, sorted.
    /// </summary>
    public IReadOnlyList<string> OwnedMachines(string userName)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT machine FROM owners WHERE user_name = $user ORDER BY machine", ("$user", userName));
            using SqliteDataReader reader = command.ExecuteReader();
            var machines = new List<string>();
            while (reader.Read())
            {
                machines.Add(reader.GetString(0));
            }

            return machines;
        }
    }
}
