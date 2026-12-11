using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Answers <see cref="ThreadRequest"/>.
/// </summary>
/// <param name="Thread">The thread identifier.</param>
/// <param name="Messages">The returned messages, oldest first.</param>
/// <param name="Omitted">The number of older messages of the thread that were not returned because of the limits.</param>
public sealed record ThreadResponse(string Thread, IReadOnlyList<ThreadEntry> Messages, int Omitted) : LocalResponse;

/// <summary>
/// A message of a thread.
/// </summary>
/// <param name="Message">The message.</param>
/// <param name="Sent">Whether the agent sent the message. Otherwise the agent received it.</param>
public sealed record ThreadEntry(MailMessage Message, bool Sent);
