using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Answers <see cref="FileRequestFrame"/>. The target daemon sends it to the hub, and the hub forwards it to the requesting daemon.
/// </summary>
/// <param name="RequestId">The identifier of the request.</param>
/// <param name="Error">An error code from <see cref="ErrorCodes"/> if the operation failed, otherwise <see langword="null"/>.</param>
/// <param name="Detail">A human-readable description of the error, or <see langword="null"/>.</param>
/// <param name="Result">The result if the operation succeeded, otherwise <see langword="null"/>.</param>
public sealed record FileResponseFrame(string RequestId, string? Error = null, string? Detail = null, FileResult? Result = null) : Frame;
