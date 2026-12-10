using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by a daemon after it connects and when a profile or a wake registration changes, see <c>docs/Design.md</c> section 4.2.
/// </summary>
/// <param name="Info">The information about the machine.</param>
public sealed record MachineInfoFrame(MachineInfo Info) : Frame;
