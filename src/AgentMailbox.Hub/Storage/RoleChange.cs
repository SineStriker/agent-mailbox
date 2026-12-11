namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The outcome of <see cref="HubStore.SetRole"/>.
/// </summary>
internal enum RoleChange
{
    /// <summary>
    /// The role was set. For <see cref="UserRole.Root"/>, the previous root became an administrator.
    /// </summary>
    Changed,

    /// <summary>
    /// The user does not exist.
    /// </summary>
    NotFound,

    /// <summary>
    /// The user is the root, whose role changes only if another user becomes the root.
    /// </summary>
    RootKept,
}
