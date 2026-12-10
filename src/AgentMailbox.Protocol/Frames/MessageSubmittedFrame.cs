namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by the hub after it stores a message submitted with <see cref="MessageSendFrame"/>.
/// </summary>
/// <param name="MessageId">The identifier of the stored message.</param>
public sealed record MessageSubmittedFrame(string MessageId) : Frame;
