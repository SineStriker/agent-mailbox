using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by a daemon to submit a message to the hub.
/// </summary>
/// <remarks>
/// The hub answers with <see cref="MessageSubmittedFrame"/> or with <see cref="ErrorFrame"/>, both
/// carrying the message identifier. Submitting the same message again is idempotent, therefore a
/// daemon resubmits every unconfirmed message after it reconnects.
/// </remarks>
/// <param name="Message">The message to submit.</param>
public sealed record MessageSendFrame(MailMessage Message) : Frame;
