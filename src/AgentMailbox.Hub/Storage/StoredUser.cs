namespace AgentMailbox.Hub.Storage;

/// <summary>
/// A hub user without the password.
/// </summary>
internal sealed record StoredUser(string Name, string Role, DateTimeOffset CreatedAt);
