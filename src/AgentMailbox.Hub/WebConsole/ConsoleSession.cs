namespace AgentMailbox.Hub.WebConsole;

/// <summary>
/// A login session of the console.
/// </summary>
/// <param name="User">The authenticated user.</param>
/// <param name="PasswordHash">The stored password hash at login. A session ends if the stored hash changes.</param>
/// <param name="CreatedAt">The login time.</param>
internal sealed record ConsoleSession(string User, string PasswordHash, DateTimeOffset CreatedAt)
{
    /// <summary>
    /// The time of the last request in the session.
    /// </summary>
    public DateTimeOffset LastSeen { get; set; } = CreatedAt;
}
