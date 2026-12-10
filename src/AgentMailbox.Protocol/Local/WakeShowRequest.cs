namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns the wake command of an agent. The daemon answers with <see cref="WakeResponse"/>.
/// </summary>
/// <param name="Agent">The agent.</param>
public sealed record WakeShowRequest(string Agent) : LocalRequest;
