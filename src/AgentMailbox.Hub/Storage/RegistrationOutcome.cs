namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The result of <see cref="HubStore.Register"/>.
/// </summary>
internal enum RegistrationOutcome
{
    /// <summary>
    /// The user was added as the first user and is therefore an administrator.
    /// </summary>
    Administrator,

    /// <summary>
    /// The user was added as an ordinary user.
    /// </summary>
    User,

    /// <summary>
    /// The hub has users and does not allow registration.
    /// </summary>
    Closed,

    /// <summary>
    /// A user with the name exists.
    /// </summary>
    Exists,
}
