namespace AgentMailbox.Foundation.IO;

/// <summary>
/// The reason for a <see cref="FileAccessException"/>.
/// </summary>
public enum FileAccessError
{
    /// <summary>
    /// A name is not valid on the platform.
    /// </summary>
    InvalidName,

    /// <summary>
    /// An entry does not exist.
    /// </summary>
    NotFound,

    /// <summary>
    /// An entry is a symbolic link or another reparse point, which is never followed.
    /// </summary>
    SymbolicLink,

    /// <summary>
    /// An entry is not a directory, but the operation requires one.
    /// </summary>
    NotADirectory,

    /// <summary>
    /// An entry is a directory, but the operation requires a file.
    /// </summary>
    NotAFile,

    /// <summary>
    /// An entry already exists, but the operation requires that it does not.
    /// </summary>
    AlreadyExists,

    /// <summary>
    /// The operating system denied access.
    /// </summary>
    AccessDenied,

    /// <summary>
    /// A root directory cannot be reached from the root of its volume.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The platform is not supported.
    /// </summary>
    Unsupported,

    /// <summary>
    /// Another input or output error.
    /// </summary>
    IOError,
}
