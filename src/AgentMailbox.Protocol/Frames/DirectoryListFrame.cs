namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by a daemon to obtain the machines that its machine may see. The hub answers with <see cref="DirectoryResponseFrame"/>.
/// </summary>
/// <param name="RequestId">Correlates the answer.</param>
public sealed record DirectoryListFrame(string RequestId) : Frame;
