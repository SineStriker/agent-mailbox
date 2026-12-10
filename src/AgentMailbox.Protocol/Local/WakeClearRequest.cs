namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Removes the wake command of an agent. The daemon answers with <see cref="WakeResponse"/> that contains the removed command.
/// </summary>
/// <param name="Agent">The agent.</param>
public sealed record WakeClearRequest(string Agent) : LocalRequest;
