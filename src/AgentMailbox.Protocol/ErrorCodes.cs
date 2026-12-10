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
    /// An unexpected error occurred.
    /// </summary>
    public const string Internal = "internal";
}
