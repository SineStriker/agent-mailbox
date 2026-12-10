using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Requests a file operation on another machine. The frame travels from the requesting daemon to the
/// hub and from the hub to the daemon of <see cref="Target"/>, which answers with <see cref="FileResponseFrame"/>.
/// </summary>
/// <remarks>
/// The hub replaces <see cref="RequestId"/> with its own identifier and sets <see cref="Source"/> to the
/// authenticated machine of the requesting session. A value of <see cref="Source"/> sent by a daemon is
/// ignored, therefore a daemon cannot request files under the identity of another machine.
/// </remarks>
/// <param name="RequestId">The identifier that the response repeats.</param>
/// <param name="Agent">The requesting agent, recorded in the audit logs.</param>
/// <param name="Target">The machine that performs the operation.</param>
/// <param name="Query">The operation.</param>
/// <param name="Source">The requesting machine, set by the hub.</param>
public sealed record FileRequestFrame(string RequestId, string Agent, string Target, FileQuery Query, string? Source = null) : Frame;
