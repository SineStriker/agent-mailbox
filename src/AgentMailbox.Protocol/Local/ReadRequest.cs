namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns a message and marks it as read. The daemon answers with <see cref="ReadResponse"/>.
/// </summary>
/// <remarks>
/// The daemon returns messages received by <paramref name="Agent"/> and messages sent by
/// <paramref name="Agent"/>. Reading a sent message does not change its state.
/// </remarks>
/// <param name="Agent">The reading agent.</param>
/// <param name="MessageId">The identifier of the message.</param>
public sealed record ReadRequest(string Agent, string MessageId) : LocalRequest;
