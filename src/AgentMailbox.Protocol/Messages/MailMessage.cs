using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// A message exchanged between agents, as specified in <c>docs/Design.md</c> section 5.1.
/// </summary>
/// <remarks>
/// A message is immutable after the sending daemon assigns its identifier.
/// </remarks>
public sealed record MailMessage
{
    /// <summary>
    /// The ULID assigned by the sending daemon, see <see cref="MessageId"/>.
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The identifier of the thread. Equals <see cref="Id"/> for the first message of a thread.
    /// </summary>
    public required string Thread { get; init; }

    /// <summary>
    /// The identifier of the message this message replies to, or <see langword="null"/>.
    /// </summary>
    public string? InReplyTo { get; init; }

    /// <summary>
    /// The sending agent.
    /// </summary>
    public required AgentAddress From { get; init; }

    /// <summary>
    /// The primary recipients. The list contains at least one address.
    /// </summary>
    public required IReadOnlyList<AgentAddress> To { get; init; }

    /// <summary>
    /// The secondary recipients.
    /// </summary>
    public IReadOnlyList<AgentAddress> Cc { get; init; } = [];

    /// <summary>
    /// The purpose of the message.
    /// </summary>
    public MessageKind Kind { get; init; } = MessageKind.Message;

    /// <summary>
    /// A single-line summary.
    /// </summary>
    public required string Subject { get; init; }

    /// <summary>
    /// The Markdown body.
    /// </summary>
    public string Body { get; init; } = "";

    /// <summary>
    /// Files referenced by the message. The message carries references and hashes, not contents.
    /// </summary>
    public IReadOnlyList<FileReference> Refs { get; init; } = [];

    /// <summary>
    /// The time the sending daemon created the message.
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Returns all recipients, primary recipients first, without duplicates.
    /// </summary>
    public IEnumerable<AgentAddress> AllRecipients() => To.Concat(Cc).Distinct();
}
