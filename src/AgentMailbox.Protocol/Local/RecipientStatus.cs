using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// The delivery state of a message for one recipient.
/// </summary>
/// <param name="Recipient">The recipient.</param>
/// <param name="Status">The state.</param>
public sealed record RecipientStatus(AgentAddress Recipient, DeliveryStatus Status);
