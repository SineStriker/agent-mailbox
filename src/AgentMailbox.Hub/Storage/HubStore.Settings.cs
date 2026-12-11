using System.Globalization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The settings of the hub and the registration of users in the console, see <c>docs/Review.md</c> section 8.1.
/// </summary>
internal sealed partial class HubStore
{
    private const string RegistrationKey = "registration";
    private const string Allowed = "allowed";

    /// <summary>
    /// Returns whether the hub has no users, in which case registration creates the administrator.
    /// </summary>
    public bool HasNoUsers()
    {
        lock (_lock)
        {
            return HasNoUsersLocked();
        }
    }

    /// <summary>
    /// Returns whether an administrator allowed registration. The default is <see langword="false"/>.
    /// </summary>
    public bool RegistrationAllowed()
    {
        lock (_lock)
        {
            return RegistrationAllowedLocked();
        }
    }

    /// <summary>
    /// Allows or disallows registration if the hub has users.
    /// </summary>
    public void SetRegistrationAllowed(bool allowed)
    {
        lock (_lock)
        {
            if (allowed)
            {
                Run("INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
                    ("$key", RegistrationKey), ("$value", Allowed));
            }
            else
            {
                Run("DELETE FROM settings WHERE key = $key", ("$key", RegistrationKey));
            }
        }
    }

    /// <summary>
    /// Adds a user who registered in the console. Registration is possible if the hub has no users, and
    /// then creates an administrator, or if registration is allowed, and then creates an ordinary user.
    /// </summary>
    /// <remarks>
    /// The check and the insertion run in one immediate transaction, which also excludes the
    /// <c>mailbox-hub</c> commands of other processes, therefore of several concurrent first registrations
    /// only one creates an administrator.
    /// </remarks>
    public RegistrationOutcome Register(string userName, string passwordHash)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            bool first = HasNoUsersLocked();
            if (!first && !RegistrationAllowedLocked())
            {
                return RegistrationOutcome.Closed;
            }

            int added = Run(
                $"""
                INSERT OR IGNORE INTO users (name, password_hash, created_at, role)
                VALUES ($name, $hash, $now, '{(first ? UserRole.Admin : UserRole.User)}')
                """,
                ("$name", userName), ("$hash", passwordHash), ("$now", Now()));
            transaction.Commit();
            return added == 0 ? RegistrationOutcome.Exists : first ? RegistrationOutcome.Administrator : RegistrationOutcome.User;
        }
    }

    private bool HasNoUsersLocked()
    {
        using SqliteCommand command = Command("SELECT NOT EXISTS (SELECT 1 FROM users)");
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
    }

    private bool RegistrationAllowedLocked()
    {
        using SqliteCommand command = Command("SELECT value FROM settings WHERE key = $key", ("$key", RegistrationKey));
        return command.ExecuteScalar() is string value && value == Allowed;
    }
}
