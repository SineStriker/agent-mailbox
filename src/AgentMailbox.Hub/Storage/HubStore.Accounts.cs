using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The users and machine owners of the hub store.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// Adds a user with the stored password form <paramref name="passwordHash"/>. The first user of the hub becomes an administrator.
    /// </summary>
    /// <returns>Whether the user was added. Returns <see langword="false"/> if the name exists.</returns>
    public bool AddUser(string userName, string passwordHash)
    {
        lock (_lock)
        {
            return Run(
                $"""
                INSERT OR IGNORE INTO users (name, password_hash, created_at, role)
                VALUES ($name, $hash, $now, CASE WHEN EXISTS (SELECT 1 FROM users) THEN '{UserRole.User}' ELSE '{UserRole.Admin}' END)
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
    /// Removes a user and the ownerships of the user.
    /// </summary>
    /// <returns>Whether the user existed.</returns>
    public bool RemoveUser(string userName)
    {
        lock (_lock)
        {
            return Run("DELETE FROM users WHERE name = $name", ("$name", userName)) == 1;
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
    /// Returns the stored password form of a user, or <see langword="null"/> if the user does not exist.
    /// </summary>
    public string? FindPasswordHash(string userName)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT password_hash FROM users WHERE name = $name", ("$name", userName));
            return command.ExecuteScalar() as string;
        }
    }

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
