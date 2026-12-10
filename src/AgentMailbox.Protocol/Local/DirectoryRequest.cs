namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Returns the machines that this machine may see, see <c>docs/Design.md</c> section 4.2. The daemon answers with <see cref="DirectoryResponse"/>.
/// </summary>
public sealed record DirectoryRequest : LocalRequest;
