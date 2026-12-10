namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Lists the messages sent by an agent with their delivery states. The daemon answers with <see cref="SentResponse"/>.
/// </summary>
/// <param name="Agent">The sending agent.</param>
/// <param name="Limit">The maximum number of messages, newest first.</param>
public sealed record SentRequest(string Agent, int Limit = 20) : LocalRequest;
