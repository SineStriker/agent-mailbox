namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Registers the wake command of an agent and replaces a previous registration. The daemon answers with <see cref="WakeResponse"/>.
/// </summary>
/// <param name="Agent">The agent that the command wakes.</param>
/// <param name="Arguments">The program and its arguments, run without a shell.</param>
/// <param name="WorkingDirectory">The absolute working directory of the command.</param>
public sealed record WakeSetRequest(string Agent, IReadOnlyList<string> Arguments, string WorkingDirectory) : LocalRequest;
