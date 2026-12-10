namespace AgentMailbox.FileSystem.Roots;

/// <summary>
/// Specifies the access that an operation requires on a root.
/// </summary>
public enum RootAccess
{
    /// <summary>
    /// The operation reads files or directories.
    /// </summary>
    Read,

    /// <summary>
    /// The operation modifies files or directories.
    /// </summary>
    Write,
}
