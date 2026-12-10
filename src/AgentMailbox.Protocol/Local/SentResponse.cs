namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Lists sent messages, newest first.
/// </summary>
/// <param name="Entries">The listed messages.</param>
public sealed record SentResponse(IReadOnlyList<SentEntry> Entries) : LocalResponse;
