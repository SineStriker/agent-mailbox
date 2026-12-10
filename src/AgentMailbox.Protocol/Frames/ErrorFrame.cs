namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Reports that the receiver rejected a frame.
/// </summary>
/// <param name="Code">A machine-readable error code from <see cref="ErrorCodes"/>.</param>
/// <param name="Detail">A human-readable description.</param>
/// <param name="MessageId">The identifier of the affected message, or <see langword="null"/>.</param>
public sealed record ErrorFrame(string Code, string Detail, string? MessageId = null) : Frame;
