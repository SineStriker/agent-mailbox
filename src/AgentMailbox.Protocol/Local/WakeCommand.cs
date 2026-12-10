namespace AgentMailbox.Protocol.Local;

/// <summary>
/// The wake command registered for an agent, see <c>docs/Design.md</c> section 9.1.
/// </summary>
/// <param name="Arguments">The program and its arguments, run without a shell.</param>
/// <param name="WorkingDirectory">The absolute working directory of the command.</param>
/// <param name="RegisteredAt">The time of the registration.</param>
public sealed record WakeCommand(IReadOnlyList<string> Arguments, string WorkingDirectory, DateTimeOffset RegisteredAt);
