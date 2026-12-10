namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns the profile of an agent. The daemon answers with <see cref="AgentResponse"/>.
/// </summary>
public sealed record AgentShowRequest(string Agent) : LocalRequest;
