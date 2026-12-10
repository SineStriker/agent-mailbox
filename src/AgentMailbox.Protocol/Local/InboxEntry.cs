using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Summarizes a received message without its body.
/// </summary>
/// <param name="MessageId">The identifier of the message.</param>
/// <param name="From">The sending agent.</param>
/// <param name="Kind">The purpose of the message.</param>
/// <param name="Subject">The subject of the message.</param>
/// <param name="CreatedAt">The time the sending daemon created the message.</param>
/// <param name="Read">Whether the agent has read the message.</param>
public sealed record InboxEntry(
    string MessageId,
    AgentAddress From,
    MessageKind Kind,
    string Subject,
    DateTimeOffset CreatedAt,
    bool Read);
