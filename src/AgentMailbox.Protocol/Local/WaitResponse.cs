namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Answers <see cref="WaitRequest"/>.
/// </summary>
/// <param name="Unread">The number of unread messages of the agent.</param>
public sealed record WaitResponse(int Unread) : LocalResponse;
