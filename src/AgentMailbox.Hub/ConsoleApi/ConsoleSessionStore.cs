using System.Security.Cryptography;
using System.Text;

using AgentMailbox.Hub.Storage;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Creates and checks the console sessions, which the hub database keeps, as specified in <c>docs/Review.md</c> section 8.1.
/// </summary>
/// <remarks>
/// <para>
/// A session ends at the end of the lifetime that the user chose at login, at logout, when the user ends it in the
/// session list, and when the stored password hash of the user changes or the user is removed. The last two
/// conditions are checked on every request because the administration commands run in another process.
/// </para>
/// <para>
/// The database keeps the SHA-256 of each token rather than the token, so that a copy of the database does not
/// contain usable tokens. Actions that release messages or change review rules additionally require that the
/// password was entered in the session within <see cref="ConfirmationWindow"/>.
/// </para>
/// </remarks>
internal sealed class ConsoleSessionStore
{
    /// <summary>
    /// The time after the last password entry during which sensitive actions need no confirmation.
    /// </summary>
    public static readonly TimeSpan ConfirmationWindow = TimeSpan.FromMinutes(15);

    /// <summary>
    /// The lifetime of the cookie of a session without an end. Browsers cap cookie lifetimes at 400 days, and the hub renews the cookie on each request.
    /// </summary>
    public static readonly TimeSpan PermanentCookieLifetime = TimeSpan.FromDays(400);

    /// <summary>
    /// The lifetime of a login that does not specify one.
    /// </summary>
    public const string DefaultLifetime = "1d";

    /// <summary>
    /// The number of hexadecimal characters of <see cref="ConsoleSession.Id"/>.
    /// </summary>
    public const int IdLength = 16;

    /// <summary>
    /// The longest User-Agent text that a session keeps.
    /// </summary>
    public const int MaxClientLength = 200;

    private const int TokenBytes = 32;

    /// <summary>
    /// The interval at which the time of the last request is written, which limits the writes to one per minute and session.
    /// </summary>
    private static readonly TimeSpan TouchInterval = TimeSpan.FromMinutes(1);

    private static readonly Dictionary<string, TimeSpan?> Lifetimes = new(StringComparer.Ordinal)
    {
        ["1d"] = TimeSpan.FromDays(1),
        ["7d"] = TimeSpan.FromDays(7),
        ["30d"] = TimeSpan.FromDays(30),
        ["never"] = null,
    };

    private readonly HubStore _store;
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a session store.
    /// </summary>
    public ConsoleSessionStore(HubStore store, TimeProvider time)
    {
        _store = store;
        _time = time;
    }

    /// <summary>
    /// Returns whether <paramref name="lifetime"/> is one of the lifetimes that a login may choose.
    /// </summary>
    public static bool IsLifetime(string lifetime) => Lifetimes.ContainsKey(lifetime);

    /// <summary>
    /// Creates a session for <paramref name="user"/>, who has just been authenticated.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="lifetime">One of <c>1d</c>, <c>7d</c>, <c>30d</c> and <c>never</c>.</param>
    /// <param name="client">The User-Agent of the browser.</param>
    /// <returns>The session token and the session, or <see langword="null"/> if the user was removed meanwhile.</returns>
    /// <exception cref="ArgumentException">Thrown if <paramref name="lifetime"/> is not a valid lifetime.</exception>
    public (string Token, ConsoleSession Session)? Create(string user, string lifetime = DefaultLifetime, string client = "")
    {
        if (!Lifetimes.TryGetValue(lifetime, out TimeSpan? duration))
        {
            throw new ArgumentException($"Unknown session lifetime '{lifetime}'.", nameof(lifetime));
        }

        string? passwordHash = _store.FindPasswordHash(user);
        if (passwordHash is null)
        {
            return null;
        }

        string token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(TokenBytes))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        DateTimeOffset now = _time.GetUtcNow();
        _store.RemoveExpiredSessions(now);
        string trimmed = new string(client.Where(c => !char.IsControl(c)).Take(MaxClientLength).ToArray());
        var session = new ConsoleSession(Key(token), user, passwordHash, now, now + duration, now, now, trimmed);
        _store.AddSession(session);
        return (token, session);
    }

    /// <summary>
    /// Returns the live session of <paramref name="token"/> and records the request, or <see langword="null"/> if the session does not exist or has ended.
    /// </summary>
    public ConsoleSession? Find(string token)
    {
        string key = Key(token);
        DateTimeOffset now = _time.GetUtcNow();
        ConsoleSession? session = _store.FindSession(key);
        if (session is null)
        {
            return null;
        }

        if (session.ExpiresAt <= now || _store.FindPasswordHash(session.User) != session.PasswordHash)
        {
            _store.RemoveSession(key);
            return null;
        }

        if (now - session.LastSeen >= TouchInterval)
        {
            _store.TouchSession(key, now);
            session = session with { LastSeen = now };
        }

        return session;
    }

    /// <summary>
    /// Returns whether the user entered the password in <paramref name="session"/> within <see cref="ConfirmationWindow"/>.
    /// </summary>
    public bool IsConfirmed(ConsoleSession session) => _time.GetUtcNow() - session.ConfirmedAt < ConfirmationWindow;

    /// <summary>
    /// Records that the user of <paramref name="session"/> has just entered the password.
    /// </summary>
    public void Confirm(ConsoleSession session) => _store.ConfirmSession(session.Key, _time.GetUtcNow());

    /// <summary>
    /// Returns the live sessions of <paramref name="user"/>, the most recently used first.
    /// </summary>
    public IReadOnlyList<ConsoleSession> List(string user)
    {
        DateTimeOffset now = _time.GetUtcNow();
        return _store.ListSessions(user).Where(session => !(session.ExpiresAt <= now)).ToList();
    }

    /// <summary>
    /// Ends the session of <paramref name="token"/> if it exists.
    /// </summary>
    public void Remove(string token) => _store.RemoveSession(Key(token));

    /// <summary>
    /// Ends the session of <paramref name="user"/> with the list identifier <paramref name="id"/>.
    /// </summary>
    /// <returns>Whether such a session existed.</returns>
    public bool RemoveById(string user, string id) =>
        List(user).FirstOrDefault(session => session.Id == id) is { } session && _store.RemoveSession(session.Key);

    private static string Key(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
