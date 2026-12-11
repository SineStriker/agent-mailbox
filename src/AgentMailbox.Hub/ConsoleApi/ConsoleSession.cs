namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// A login session of the console, see <c>docs/Review.md</c> section 8.1.
/// </summary>
/// <param name="Key">The hexadecimal SHA-256 of the session token.</param>
/// <param name="User">The authenticated user.</param>
/// <param name="PasswordHash">The stored password hash at login. A session ends if the stored hash changes.</param>
/// <param name="CreatedAt">The login time.</param>
/// <param name="ExpiresAt">The end of the session, or <see langword="null"/> for a session without an end.</param>
/// <param name="LastSeen">The time of the last request.</param>
/// <param name="ConfirmedAt">The last time that the user entered the password in this session, at login or with <c>POST /api/confirm</c>.</param>
/// <param name="Client">The User-Agent of the browser at login, truncated.</param>
internal sealed record ConsoleSession(
    string Key,
    string User,
    string PasswordHash,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset LastSeen,
    DateTimeOffset ConfirmedAt,
    string Client)
{
    /// <summary>
    /// The identifier of the session in the session list: the first characters of <see cref="Key"/>, which cannot be used to log in.
    /// </summary>
    public string Id => Key[..ConsoleSessionStore.IdLength];
}
