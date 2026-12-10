using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by the hub in answer to <see cref="ReviewListFrame"/> or <see cref="ReviewActionFrame"/>.
/// </summary>
/// <param name="RequestId">The identifier of the request.</param>
/// <param name="Error">An error code from <see cref="ErrorCodes"/> if the request failed, otherwise <see langword="null"/>.</param>
/// <param name="Detail">A human-readable description of the error, or <see langword="null"/>.</param>
/// <param name="Entries">The pending items in answer to <see cref="ReviewListFrame"/>, otherwise <see langword="null"/>.</param>
public sealed record ReviewResponseFrame(
    string RequestId,
    string? Error = null,
    string? Detail = null,
    IReadOnlyList<ReviewEntry>? Entries = null) : Frame;
