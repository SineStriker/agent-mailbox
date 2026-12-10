namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns the state of the local daemon. The daemon answers with <see cref="StatusResponse"/>.
/// </summary>
public sealed record StatusRequest : LocalRequest;
