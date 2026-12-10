namespace AgentMailbox.Hub.Storage;

/// <summary>
/// A registered machine without its token.
/// </summary>
internal sealed record StoredMachine(string Id, DateTimeOffset CreatedAt);
