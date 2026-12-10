using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// An authenticated connection from the daemon of one machine, over any transport.
/// </summary>
/// <param name="MachineId">The machine authenticated by the transport: by its token over WebSocket, or by its SSH key over the SSH transport.</param>
/// <param name="Channel">The frame channel of the connection. The session owner disposes the channel.</param>
internal sealed record HubSession(string MachineId, FrameChannel Channel);
