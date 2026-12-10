using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by a recipient daemon to report that a message was stored or read.
/// </summary>
/// <param name="MessageId">The identifier of the message.</param>
/// <param name="Status">
/// <see cref="DeliveryStatus.Delivered"/> if the daemon stored the message for all local recipients,
/// or <see cref="DeliveryStatus.Read"/> if the agent named by <paramref name="Agent"/> read the message.
/// </param>
/// <param name="Agent">The reading agent if <paramref name="Status"/> is <see cref="DeliveryStatus.Read"/>, otherwise <see langword="null"/>.</param>
public sealed record MessageAckFrame(string MessageId, DeliveryStatus Status, string? Agent = null) : Frame;
