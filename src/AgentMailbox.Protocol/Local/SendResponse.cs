using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Reports the identifier of a queued message.
/// </summary>
/// <param name="MessageId">The identifier assigned by the daemon.</param>
/// <param name="Status">The state of the message when the daemon answered.</param>
public sealed record SendResponse(string MessageId, DeliveryStatus Status) : LocalResponse;
