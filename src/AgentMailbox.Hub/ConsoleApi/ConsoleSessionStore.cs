using System.Security.Cryptography;
using System.Text;

using AgentMailbox.Hub.Storage;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Keeps the console sessions in memory, as specified in <c>docs/Review.md</c> section 8.
/// </summary>
/// <remarks>
/// <para>
/// A session ends after <see cref="IdleTimeout"/> without a request, <see cref="MaxLifetime"/> after
/// login, at logout, when the hub restarts, and when the stored password hash of the user changes or
/// the user is removed. The last two conditions are checked on every request because the
/// administration commands run in another process.
/// </para>
/// <para>
/// The store keeps the SHA-256 hash of each token rather than the token, so that a memory dump of the
/// hub does not contain usable tokens.
/// </para>
/// </remarks>
internal sealed class ConsoleSessionStore
{
    /// <summary>
    /// The time without a request after which a session ends.
    /// </summary>
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The time after login at which a session ends.
    /// </summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(12);

    private const int TokenBytes = 32;

    private readonly HubStore _store;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, ConsoleSession> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a session store.
    /// </summary>
    public ConsoleSessionStore(HubStore store, TimeProvider time)
    {
        _store = store;
        _time = time;
    }

    /// <summary>
    /// Creates a session for <paramref name="user"/>, who has just been authenticated.
    /// </summary>
    /// <returns>The session token, or <see langword="null"/> if the user was removed meanwhile.</returns>
    public string? Create(string user)
    {
        string? passwordHash = _store.FindPasswordHash(user);
        if (passwordHash is null)
        {
            return null;
        }

        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(TokenBytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        DateTimeOffset now = _time.GetUtcNow();
        lock (_lock)
        {
            foreach (string key in _sessions.Where(pair => !IsLive(pair.Value, now)).Select(pair => pair.Key).ToList())
            {
                _sessions.Remove(key);
            }

            _sessions[Key(token)] = new ConsoleSession(user, passwordHash, now);
        }

        return token;
    }

    /// <summary>
    /// Returns the live session of <paramref name="token"/> and records the request, or <see langword="null"/> if the session does not exist or has ended.
    /// </summary>
    public ConsoleSession? Find(string token)
    {
        string key = Key(token);
        DateTimeOffset now = _time.GetUtcNow();
        ConsoleSession? session;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out session) || !IsLive(session, now))
            {
                _sessions.Remove(key);
                return null;
            }
        }

        if (_store.FindPasswordHash(session.User) != session.PasswordHash)
        {
            Remove(token);
            return null;
        }

        lock (_lock)
        {
            session.LastSeen = now;
        }

        return session;
    }

    /// <summary>
    /// Ends the session of <paramref name="token"/> if it exists.
    /// </summary>
    public void Remove(string token)
    {
        lock (_lock)
        {
            _sessions.Remove(Key(token));
        }
    }

    private static bool IsLive(ConsoleSession session, DateTimeOffset now) =>
        now - session.LastSeen < IdleTimeout && now - session.CreatedAt < MaxLifetime;

    private static string Key(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
