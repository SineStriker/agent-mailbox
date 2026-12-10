namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// Reports that the transport of a <see cref="FrameChannel"/> failed or closed, independent of the kind of transport.
/// </summary>
public sealed class FrameChannelException : IOException
{
    /// <summary>
    /// Initializes an exception that wraps the error of the transport.
    /// </summary>
    public FrameChannelException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
