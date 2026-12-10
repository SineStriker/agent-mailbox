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
    /// The user is locked after repeated login failures, or a machine exceeded the limit of file requests per minute.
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
    /// The target machine of a file request is not connected to the hub.
    /// </summary>
    public const string TargetOffline = "target_offline";

    /// <summary>
    /// The target machine did not answer a file request in time.
    /// </summary>
    public const string Timeout = "timeout";

    /// <summary>
    /// The path of a file request is malformed, absolute, or contains <c>..</c>.
    /// </summary>
    public const string InvalidPath = "invalid_path";

    /// <summary>
    /// No root has the given name, or the requesting machine has no access to it. Both cases are reported identically.
    /// </summary>
    public const string UnknownRoot = "unknown_root";

    /// <summary>
    /// The path names or passes through a symbolic link, which file operations do not follow.
    /// </summary>
    public const string SymbolicLink = "symbolic_link";

    /// <summary>
    /// The directory of the root cannot be opened at the path resolved when the daemon started.
    /// </summary>
    public const string RootUnavailable = "root_unavailable";

    /// <summary>
    /// The operation requires a regular file.
    /// </summary>
    public const string NotAFile = "not_a_file";

    /// <summary>
    /// The operation requires a directory.
    /// </summary>
    public const string NotADirectory = "not_a_directory";

    /// <summary>
    /// The file or the result exceeds a size limit.
    /// </summary>
    public const string TooLarge = "too_large";

    /// <summary>
    /// The path exists, but the operation requires that it does not.
    /// </summary>
    public const string AlreadyExists = "already_exists";

    /// <summary>
    /// The current content of the file differs from the expected SHA-256.
    /// </summary>
    public const string Conflict = "conflict";

    /// <summary>
    /// The path matches the deny list of the target machine, or the operation is disabled for the root.
    /// </summary>
    public const string Denied = "denied";

    /// <summary>
    /// The patch does not apply exactly to the current content of the file.
    /// </summary>
    public const string PatchFailed = "patch_failed";

    /// <summary>
    /// The review policy requires a review of the write request, which the hub does not support yet.
    /// </summary>
    public const string ReviewRequired = "review_required";

    /// <summary>
    /// The operating system of the target machine denied access.
    /// </summary>
    public const string AccessDenied = "access_denied";

    /// <summary>
    /// The target machine does not support file operations on its platform.
    /// </summary>
    public const string Unsupported = "unsupported";

    /// <summary>
    /// Another input or output error occurred on the target machine.
    /// </summary>
    public const string IOError = "io_error";

    /// <summary>
    /// An unexpected error occurred.
    /// </summary>
    public const string Internal = "internal";
}
