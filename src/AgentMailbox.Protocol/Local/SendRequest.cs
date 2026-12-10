using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Queues a message for sending. The daemon answers with <see cref="SendResponse"/>.
/// </summary>
/// <remarks>
/// The daemon assigns the identifier, the thread, the sender machine and the creation time.
/// Recipients are given as text and validated by the daemon.
/// </remarks>
/// <param name="Agent">The sending agent on the local machine.</param>
/// <param name="To">The primary recipients in the form <c>agent@machine</c>.</param>
/// <param name="Cc">The secondary recipients in the form <c>agent@machine</c>.</param>
/// <param name="Kind">The purpose of the message.</param>
/// <param name="Subject">A single-line summary.</param>
/// <param name="Body">The Markdown body.</param>
/// <param name="InReplyTo">The identifier of the message this message replies to, or <see langword="null"/>.</param>
public sealed record SendRequest(
    string Agent,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    MessageKind Kind,
    string Subject,
    string Body,
    string? InReplyTo = null) : LocalRequest;
