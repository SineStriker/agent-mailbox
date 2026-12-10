namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// The first line that a daemon sends over the SSH transport, before any frame, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <param name="Protocol">The protocol version of the daemon.</param>
public sealed record StreamPreamble(int Protocol);
