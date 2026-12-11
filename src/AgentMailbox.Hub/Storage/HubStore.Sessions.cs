using System.Globalization;

using AgentMailbox.Hub.ConsoleApi;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The console sessions, see <c>docs/Review.md</c> section 8.1. The store holds the SHA-256 of each token, never the token.
/// </summary>
internal sealed partial class HubStore
{
    private const string SessionColumns = "token_sha256, user, password_hash, created_at, expires_at, last_seen, confirmed_at, client";

    /// <summary>
    /// Adds a session.
    /// </summary>
    public void AddSession(ConsoleSession session)
    {
        lock (_lock)
        {
            Run($"INSERT INTO console_sessions ({SessionColumns}) VALUES ($key, $user, $hash, $created, $expires, $seen, $confirmed, $client)",
                ("$key", session.Key), ("$user", session.User), ("$hash", session.PasswordHash), ("$created", Time(session.CreatedAt)),
                ("$expires", session.ExpiresAt is { } expires ? Time(expires) : null), ("$seen", Time(session.LastSeen)),
                ("$confirmed", Time(session.ConfirmedAt)), ("$client", session.Client));
        }
    }

    /// <summary>
    /// Returns the session whose token has the SHA-256 <paramref name="key"/>, or <see langword="null"/>.
    /// </summary>
    public ConsoleSession? FindSession(string key)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command($"SELECT {SessionColumns} FROM console_sessions WHERE token_sha256 = $key", ("$key", key));
            return ReadSessions(command).SingleOrDefault();
        }
    }

    /// <summary>
    /// Returns the sessions of <paramref name="user"/>, the most recently used first.
    /// </summary>
    public IReadOnlyList<ConsoleSession> ListSessions(string user)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command($"SELECT {SessionColumns} FROM console_sessions WHERE user = $user ORDER BY last_seen DESC", ("$user", user));
            return ReadSessions(command);
        }
    }

    /// <summary>
    /// Records the time of the last request of a session.
    /// </summary>
    public void TouchSession(string key, DateTimeOffset time)
    {
        lock (_lock)
        {
            Run("UPDATE console_sessions SET last_seen = $time WHERE token_sha256 = $key", ("$key", key), ("$time", Time(time)));
        }
    }

    /// <summary>
    /// Records that the user of a session entered the password.
    /// </summary>
    public void ConfirmSession(string key, DateTimeOffset time)
    {
        lock (_lock)
        {
            Run("UPDATE console_sessions SET confirmed_at = $time WHERE token_sha256 = $key", ("$key", key), ("$time", Time(time)));
        }
    }

    /// <summary>
    /// Removes a session.
    /// </summary>
    /// <returns>Whether the session existed.</returns>
    public bool RemoveSession(string key)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("DELETE FROM console_sessions WHERE token_sha256 = $key", ("$key", key));
            return command.ExecuteNonQuery() == 1;
        }
    }

    /// <summary>
    /// Removes the sessions that expired before <paramref name="now"/>.
    /// </summary>
    public void RemoveExpiredSessions(DateTimeOffset now)
    {
        lock (_lock)
        {
            // The times are stored as round-trip UTC text of fixed width, therefore text order is time order.
            Run("DELETE FROM console_sessions WHERE expires_at IS NOT NULL AND expires_at <= $now", ("$now", Time(now)));
        }
    }

    /// <summary>
    /// Formats a time as round-trip UTC text, which <c>ParseTime</c> reads back.
    /// </summary>
    private static string Time(DateTimeOffset time) => time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static List<ConsoleSession> ReadSessions(SqliteCommand command)
    {
        using SqliteDataReader reader = command.ExecuteReader();
        var sessions = new List<ConsoleSession>();
        while (reader.Read())
        {
            sessions.Add(new ConsoleSession(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                ParseTime(reader.GetString(3)),
                reader.IsDBNull(4) ? null : ParseTime(reader.GetString(4)),
                ParseTime(reader.GetString(5)),
                ParseTime(reader.GetString(6)),
                reader.GetString(7)));
        }

        return sessions;
    }
}
