namespace AgentMailbox.FileSystem;

/// <summary>
/// Specifies the type of a directory entry.
/// </summary>
public enum FileKind
{
    /// <summary>
    /// A regular file.
    /// </summary>
    File,

    /// <summary>
    /// A directory.
    /// </summary>
    Directory,

    /// <summary>
    /// A symbolic link or another reparse point. File operations do not follow it.
    /// </summary>
    SymbolicLink,

    /// <summary>
    /// A device, a named pipe, a socket, or an entry of unknown type. File operations do not open it.
    /// </summary>
    Other,
}
