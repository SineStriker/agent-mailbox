namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The outcome of <see cref="HubStore.InsertMessage"/>.
/// </summary>
internal enum InsertOutcome
{
    /// <summary>
    /// The message was stored.
    /// </summary>
    Inserted,

    /// <summary>
    /// An identical message was stored earlier. A daemon resubmits messages after reconnecting.
    /// </summary>
    AlreadyStored,

    /// <summary>
    /// A different message with the same identifier exists.
    /// </summary>
    Conflict,
}
