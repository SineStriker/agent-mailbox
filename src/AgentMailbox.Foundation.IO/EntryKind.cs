namespace AgentMailbox.Foundation.IO;

/// <summary>
/// The type of a directory entry, determined without following symbolic links.
/// </summary>
public enum EntryKind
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
    /// A symbolic link, or on Windows another reparse point.
    /// </summary>
    SymbolicLink,

    /// <summary>
    /// Another type, such as a device, a socket or a named pipe.
    /// </summary>
    Other,
}
