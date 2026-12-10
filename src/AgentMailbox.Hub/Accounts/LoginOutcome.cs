namespace AgentMailbox.Hub.Accounts;

/// <summary>
/// Specifies the result of a password check.
/// </summary>
internal enum LoginOutcome
{
    /// <summary>
    /// The user exists and the password matches.
    /// </summary>
    Success,

    /// <summary>
    /// The user does not exist or the password does not match.
    /// </summary>
    /// <remarks>
    /// Both cases share one outcome so that a caller cannot learn which user names exist.
    /// </remarks>
    Failed,

    /// <summary>
    /// The user is locked after repeated failures. The password was not checked.
    /// </summary>
    Locked,
}
