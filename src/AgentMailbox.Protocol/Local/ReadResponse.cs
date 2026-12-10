using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns a complete message.
/// </summary>
/// <param name="Message">The message.</param>
public sealed record ReadResponse(MailMessage Message) : LocalResponse;
