using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// A delivery state that has not been reported to the sending machine.
/// </summary>
/// <param name="MessageId">The identifier of the message.</param>
/// <param name="Recipient">The recipient.</param>
/// <param name="Status">The current state.</param>
internal sealed record PendingReceipt(string MessageId, AgentAddress Recipient, DeliveryStatus Status);
