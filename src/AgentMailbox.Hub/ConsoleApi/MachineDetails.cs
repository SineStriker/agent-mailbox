using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The reported information about a machine and its visibility grants, for its owners and administrators, see <c>docs/Review.md</c> section 8.1.
/// </summary>
/// <param name="Id">The machine identifier.</param>
/// <param name="Online">Whether the daemon of the machine is connected.</param>
/// <param name="ReportedAt">The time of the latest report, or <see langword="null"/> if the machine never reported.</param>
/// <param name="DaemonVersion">The reported version of the daemon.</param>
/// <param name="Os">The reported runtime identifier.</param>
/// <param name="Agents">The reported agents with their latest activity.</param>
/// <param name="Roots">The reported roots.</param>
/// <param name="Viewers">The machines that the owners allow to see the machine.</param>
/// <param name="Owner">Whether the current user owns the machine and may change <paramref name="Viewers"/>.</param>
internal sealed record MachineDetails(
    string Id,
    bool Online,
    DateTimeOffset? ReportedAt,
    string? DaemonVersion,
    string? Os,
    IReadOnlyList<ReportedAgent> Agents,
    IReadOnlyList<ReportedRoot> Roots,
    IReadOnlyList<string> Viewers,
    bool Owner);

/// <summary>
/// The body of <c>PUT /api/machines/{id}/viewers</c>.
/// </summary>
/// <param name="Viewers">The machines that may see the machine.</param>
internal sealed record ViewersRequest(IReadOnlyList<string> Viewers);
