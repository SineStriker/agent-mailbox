namespace AgentMailbox.Daemon.Storage;

/// <summary>
/// Specifies the folder of an exported outgoing message.
/// </summary>
internal enum OutgoingFolder
{
    /// <summary>
    /// The hub has not confirmed the message.
    /// </summary>
    Queued,

    /// <summary>
    /// The hub stored the message.
    /// </summary>
    Sent,

    /// <summary>
    /// The hub rejected the message.
    /// </summary>
    Rejected,
}
