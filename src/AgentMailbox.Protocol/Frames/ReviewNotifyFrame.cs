namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by the hub when the number of pending review items of the machine of the daemon has increased, see <c>docs/Design.md</c> section 7.3.
/// </summary>
/// <param name="Pending">The number of pending review items of the machine. The frame carries no content of the items.</param>
public sealed record ReviewNotifyFrame(int Pending) : Frame;
