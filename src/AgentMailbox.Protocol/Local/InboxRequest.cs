namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Lists the received messages of an agent. The daemon answers with <see cref="InboxResponse"/>.
/// </summary>
/// <param name="Agent">The agent whose inbox is listed.</param>
/// <param name="IncludeRead">Whether read messages are included.</param>
public sealed record InboxRequest(string Agent, bool IncludeRead = false) : LocalRequest;
