namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by the hub after it authenticates a daemon. The daemon sends no frame before it receives this frame.
/// </summary>
/// <param name="MachineId">The machine identifier bound to the token of the daemon.</param>
/// <param name="ProtocolVersion">The protocol version of the hub.</param>
public sealed record HelloFrame(string MachineId, int ProtocolVersion) : Frame;
