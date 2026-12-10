using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Summarizes a sent message and its delivery state for each recipient.
/// </summary>
/// <param name="MessageId">The identifier of the message.</param>
/// <param name="Subject">The subject of the message.</param>
/// <param name="CreatedAt">The time the daemon created the message.</param>
/// <param name="Status">The state of the message as a whole: <see cref="DeliveryStatus.Queued"/>, <see cref="DeliveryStatus.Submitted"/> or <see cref="DeliveryStatus.Failed"/>.</param>
/// <param name="Recipients">The state for each recipient, as last reported by the hub.</param>
/// <param name="Error">The error reported by the hub if <paramref name="Status"/> is <see cref="DeliveryStatus.Failed"/>, otherwise <see langword="null"/>.</param>
public sealed record SentEntry(
    string MessageId,
    string Subject,
    DateTimeOffset CreatedAt,
    DeliveryStatus Status,
    IReadOnlyList<RecipientStatus> Recipients,
    string? Error = null);
