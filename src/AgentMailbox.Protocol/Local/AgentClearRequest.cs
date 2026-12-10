namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Removes the profile of an agent. The wake command is kept. The daemon answers with <see cref="AgentResponse"/>.
/// </summary>
public sealed record AgentClearRequest(string Agent) : LocalRequest;
