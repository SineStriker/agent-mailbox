namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Reports the state of the local daemon.
/// </summary>
/// <param name="MachineId">The machine identifier from the daemon configuration.</param>
/// <param name="HubUrl">The URL of the hub.</param>
/// <param name="Connected">Whether the daemon is connected to the hub and authenticated.</param>
/// <param name="QueuedMessages">The number of messages not yet confirmed by the hub.</param>
public sealed record StatusResponse(string MachineId, string HubUrl, bool Connected, int QueuedMessages) : LocalResponse;
