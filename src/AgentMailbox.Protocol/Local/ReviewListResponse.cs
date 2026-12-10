using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Lists pending review items, oldest first.
/// </summary>
/// <param name="Entries">The items.</param>
public sealed record ReviewListResponse(IReadOnlyList<ReviewEntry> Entries) : LocalResponse;
