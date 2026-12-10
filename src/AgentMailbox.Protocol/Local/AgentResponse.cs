using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Answers an agent request.
/// </summary>
/// <param name="Agent">The agent.</param>
/// <param name="Profile">The profile after a set or show request, the removed profile after a clear request, or <see langword="null"/> if none exists.</param>
/// <param name="Wake">Whether the agent has a wake command.</param>
public sealed record AgentResponse(string Agent, AgentProfile? Profile = null, bool Wake = false) : LocalResponse;
