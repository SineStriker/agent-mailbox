namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns the messages of a thread that an agent received or sent, and marks the received ones as read.
/// The daemon answers with <see cref="ThreadResponse"/>.
/// </summary>
/// <param name="Agent">The agent.</param>
/// <param name="Id">A message identifier, or a thread identifier if no message with this identifier is stored.</param>
/// <param name="Limit">The largest number of messages to return, newest first before ordering.</param>
public sealed record ThreadRequest(string Agent, string Id, int Limit) : LocalRequest;
