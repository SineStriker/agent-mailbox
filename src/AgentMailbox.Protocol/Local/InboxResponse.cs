namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Lists received messages, oldest first.
/// </summary>
/// <param name="Entries">The listed messages.</param>
public sealed record InboxResponse(IReadOnlyList<InboxEntry> Entries) : LocalResponse;
