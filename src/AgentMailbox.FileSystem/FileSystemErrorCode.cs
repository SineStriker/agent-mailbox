namespace AgentMailbox.FileSystem;

/// <summary>
/// Specifies why a file operation failed.
/// </summary>
public enum FileSystemErrorCode
{
    /// <summary>
    /// The path is malformed, absolute, contains <c>..</c>, or contains a character or name that is not accepted.
    /// </summary>
    InvalidPath,

    /// <summary>
    /// No root has the given name, or the requesting machine has no access to the root.
    /// </summary>
    UnknownRoot,

    /// <summary>
    /// The directory of the root cannot be opened at its path resolved at startup.
    /// </summary>
    RootUnavailable,

    /// <summary>
    /// The path does not exist.
    /// </summary>
    NotFound,

    /// <summary>
    /// The path names a symbolic link or another reparse point, which file operations do not follow.
    /// </summary>
    SymbolicLink,

    /// <summary>
    /// The path names a directory, but the operation requires a regular file.
    /// </summary>
    NotAFile,

    /// <summary>
    /// The path names a file, but the operation requires a directory.
    /// </summary>
    NotADirectory,

    /// <summary>
    /// The file or the result exceeds a size limit.
    /// </summary>
    TooLarge,

    /// <summary>
    /// The path exists, but the operation requires that it does not.
    /// </summary>
    AlreadyExists,

    /// <summary>
    /// The current content of the file differs from the expected SHA-256.
    /// </summary>
    Conflict,

    /// <summary>
    /// The path matches the deny list, or the operation is disabled for the root.
    /// </summary>
    Denied,

    /// <summary>
    /// The patch does not apply exactly to the current content of the file.
    /// </summary>
    PatchFailed,

    /// <summary>
    /// The operating system denied access.
    /// </summary>
    AccessDenied,

    /// <summary>
    /// The operation is not available on this platform.
    /// </summary>
    Unsupported,

    /// <summary>
    /// Another input or output error occurred.
    /// </summary>
    IOError,
}
