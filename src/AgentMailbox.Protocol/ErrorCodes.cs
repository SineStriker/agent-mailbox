namespace AgentMailbox.Protocol;

/// <summary>
/// Defines the error codes used in frames and local responses.
/// </summary>
public static class ErrorCodes
{
    /// <summary>
    /// The request is malformed or violates a limit.
    /// </summary>
    public const string InvalidRequest = "invalid_request";

    /// <summary>
    /// The sender of a message is not an agent on the authenticated machine.
    /// </summary>
    public const string SenderMismatch = "sender_mismatch";

    /// <summary>
    /// A recipient machine is not registered on the hub.
    /// </summary>
    public const string UnknownMachine = "unknown_machine";

    /// <summary>
    /// A message with the same identifier and different content already exists.
    /// </summary>
    public const string DuplicateMessage = "duplicate_message";

    /// <summary>
    /// The requested message does not exist.
    /// </summary>
    public const string NotFound = "not_found";

    /// <summary>
    /// The CLI did not name the agent, see <see cref="ProtocolConstants.AgentEnvironmentVariable"/>.
    /// </summary>
    public const string MissingAgent = "missing_agent";

    /// <summary>
    /// The user name or the password is wrong.
    /// </summary>
    public const string Unauthorized = "unauthorized";

    /// <summary>
    /// The user is locked after repeated login failures.
    /// </summary>
    public const string RateLimited = "rate_limited";

    /// <summary>
    /// The review item was already decided.
    /// </summary>
    public const string AlreadyDecided = "already_decided";

    /// <summary>
    /// The daemon is not connected to the hub, or the hub did not answer in time.
    /// </summary>
    public const string HubUnavailable = "hub_unavailable";

    /// <summary>
    /// An unexpected error occurred.
    /// </summary>
    public const string Internal = "internal";
}
