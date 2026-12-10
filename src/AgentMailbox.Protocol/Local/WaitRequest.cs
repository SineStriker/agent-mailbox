namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Waits until an agent has unread messages, see <c>docs/Design.md</c> section 9.3. The daemon answers with
/// <see cref="WaitResponse"/> immediately if unread messages exist, otherwise when a message arrives.
/// </summary>
/// <param name="Agent">The agent.</param>
public sealed record WaitRequest(string Agent) : LocalRequest;
