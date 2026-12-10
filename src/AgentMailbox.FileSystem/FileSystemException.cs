namespace AgentMailbox.FileSystem;

/// <summary>
/// Reports that a file operation was rejected or failed.
/// </summary>
/// <remarks>
/// The message names paths only relative to the root, so that the absolute layout of the target machine is not disclosed to the requesting machine.
/// </remarks>
public sealed class FileSystemException : Exception
{
    /// <summary>
    /// Initializes an exception with an error code and a message.
    /// </summary>
    public FileSystemException(FileSystemErrorCode code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>
    /// The reason of the failure.
    /// </summary>
    public FileSystemErrorCode Code { get; }
}
