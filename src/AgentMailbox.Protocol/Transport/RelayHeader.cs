namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// The first line that <c>mailbox-hub relay</c> sends to the local socket of the hub, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <param name="Machine">The machine bound to the SSH key by the forced command, never a value sent by the daemon.</param>
/// <param name="Protocol">The protocol version from the <see cref="StreamPreamble"/> of the daemon.</param>
public sealed record RelayHeader(string Machine, int Protocol);
