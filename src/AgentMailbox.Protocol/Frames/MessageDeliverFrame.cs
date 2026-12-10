using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by the hub to deliver a message to the daemon of a recipient machine.
/// </summary>
/// <remarks>
/// The hub sends one frame per message and machine, and repeats the frame after each reconnection
/// until the daemon acknowledges it with <see cref="MessageAckFrame"/> and <see cref="DeliveryStatus.Delivered"/>.
/// The daemon therefore stores messages idempotently.
/// </remarks>
/// <param name="Message">The delivered message.</param>
public sealed record MessageDeliverFrame(MailMessage Message) : Frame;
