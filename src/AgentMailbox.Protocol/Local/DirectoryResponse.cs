using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Answers <see cref="DirectoryRequest"/>.
/// </summary>
/// <param name="Machines">The visible machines, sorted by identifier.</param>
public sealed record DirectoryResponse(IReadOnlyList<DirectoryMachine> Machines) : LocalResponse;
