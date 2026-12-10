namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Answers a wake request.
/// </summary>
/// <param name="Agent">The agent.</param>
/// <param name="Command">The registered command after a set or show request, the removed command after a clear request, or <see langword="null"/> if none exists.</param>
public sealed record WakeResponse(string Agent, WakeCommand? Command = null) : LocalResponse;
