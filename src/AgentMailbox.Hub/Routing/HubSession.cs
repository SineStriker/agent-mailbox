using System.Net.WebSockets;

using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// An authenticated WebSocket connection from the daemon of one machine.
/// </summary>
/// <param name="MachineId">The machine bound to the token presented by the daemon.</param>
/// <param name="Socket">The accepted WebSocket. The session owner disposes the socket.</param>
internal sealed record HubSession(string MachineId, WebSocket Socket)
{
    /// <summary>
    /// The frame channel over <see cref="Socket"/>.
    /// </summary>
    public FrameChannel Channel { get; } = new(Socket);
}
