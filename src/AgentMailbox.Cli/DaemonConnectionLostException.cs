namespace AgentMailbox.Cli;

/// <summary>
/// Indicates that the connection to the local daemon ended before the daemon returned a response.
/// </summary>
/// <remarks>
/// The daemon closes its connections when it stops or restarts. The CLI reports the loss as an unreachable daemon and does not
/// treat it as an unhandled error.
/// </remarks>
internal sealed class DaemonConnectionLostException(string message, Exception? innerException = null)
    : IOException(message, innerException);
