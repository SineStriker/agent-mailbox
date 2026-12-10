namespace AgentMailbox.Foundation.IO;

/// <summary>
/// The exception that <see cref="NativeFiles"/> throws if an operation fails.
/// </summary>
public sealed class FileAccessException : Exception
{
    /// <summary>
    /// Initializes a new instance with the reason <paramref name="error"/> and a message that names the entry.
    /// </summary>
    public FileAccessException(FileAccessError error, string message)
        : base(message)
    {
        Error = error;
    }

    /// <summary>
    /// The reason for the failure.
    /// </summary>
    public FileAccessError Error { get; }
}
