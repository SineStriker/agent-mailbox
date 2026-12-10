using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Answers <see cref="DirectoryListFrame"/>.
/// </summary>
/// <param name="RequestId">The identifier of the request.</param>
/// <param name="Machines">The visible machines, sorted by identifier.</param>
public sealed record DirectoryResponseFrame(string RequestId, IReadOnlyList<DirectoryMachine> Machines) : Frame;
