namespace AgentMailbox.Protocol;

/// <summary>
/// Defines values that the hub, the daemon and the CLI must agree on.
/// </summary>
public static class ProtocolConstants
{
    /// <summary>
    /// The version of the hub and daemon protocol. The hub rejects daemons with a different version.
    /// </summary>
    public const int ProtocolVersion = 5;

    /// <summary>
    /// The largest content of one file write, and the largest patch, in bytes. The default write
    /// limit of the file system library has the same value.
    /// </summary>
    public const int MaxWriteBytes = 2 << 20;

    /// <summary>
    /// The largest number of operations in one file batch.
    /// </summary>
    public const int MaxBatchOperations = 1_000;

    /// <summary>
    /// The reserved machine identifier of the hub. No machine can register with this identifier.
    /// </summary>
    public const string HubMachineId = "hub";

    /// <summary>
    /// The agent name that sends the rejection notices of the review, as <c>review@hub</c>.
    /// </summary>
    public const string ReviewAgent = "review";

    /// <summary>
    /// The path of the WebSocket endpoint on the hub.
    /// </summary>
    public const string WebSocketPath = "/ws";

    /// <summary>
    /// The HTTP header that carries the protocol version of the daemon.
    /// </summary>
    public const string ProtocolVersionHeader = "X-Mailbox-Protocol";

    /// <summary>
    /// The maximum size of one frame in bytes, after UTF-8 encoding.
    /// </summary>
    public const int MaxFrameBytes = 4 * 1024 * 1024;

    /// <summary>
    /// The maximum size of a message body in bytes, after UTF-8 encoding.
    /// </summary>
    public const int MaxBodyBytes = 1024 * 1024;

    /// <summary>
    /// The maximum length of a message subject in characters.
    /// </summary>
    public const int MaxSubjectLength = 200;

    /// <summary>
    /// The maximum number of recipients of one message, counting primary and secondary recipients.
    /// </summary>
    public const int MaxRecipients = 32;

    /// <summary>
    /// The environment variable that names the agent using the CLI.
    /// </summary>
    public const string AgentEnvironmentVariable = "MAILBOX_AGENT";

    /// <summary>
    /// The environment variable that overrides the path of the local socket.
    /// </summary>
    public const string SocketEnvironmentVariable = "MAILBOX_SOCKET";

    /// <summary>
    /// The environment variable that names the hub user running the review commands.
    /// </summary>
    public const string UserEnvironmentVariable = "MAILBOX_USER";

    /// <summary>
    /// The maximum length of a password in characters.
    /// </summary>
    public const int MaxPasswordLength = 1024;
}
