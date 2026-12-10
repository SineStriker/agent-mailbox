using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by the hub to the sending daemon if the delivery state of a message changes for a recipient.
/// </summary>
/// <param name="MessageId">The identifier of the message.</param>
/// <param name="Recipient">The recipient whose state changed.</param>
/// <param name="Status">The new state.</param>
public sealed record MessageReceiptFrame(string MessageId, AgentAddress Recipient, DeliveryStatus Status) : Frame;
