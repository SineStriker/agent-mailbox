using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Frames;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Stores the information that daemons report and answers directory requests, see <c>docs/Design.md</c> section 4.2.
/// </summary>
/// <remarks>
/// The information is shown only. The hub never uses it for a review or file decision.
/// </remarks>
internal sealed class MachineDirectory
{
    private readonly HubStore _store;
    private readonly ConnectionRegistry _registry;

    /// <summary>
    /// Initializes a directory.
    /// </summary>
    public MachineDirectory(HubStore store, ConnectionRegistry registry)
    {
        _store = store;
        _registry = registry;
    }

    /// <summary>
    /// Validates and stores a report of the machine of <paramref name="session"/>.
    /// </summary>
    public async Task HandleInfoAsync(HubSession session, MachineInfoFrame frame, CancellationToken cancellationToken)
    {
        if (AgentProfileRules.Validate(frame.Info) is { } problem)
        {
            await session.Channel.SendAsync(new ErrorFrame(ErrorCodes.InvalidRequest, problem), cancellationToken);
            return;
        }

        // The hub determines the latest activity itself, therefore a reported value is discarded.
        MachineInfo info = frame.Info with { Agents = [.. frame.Info.Agents.Select(a => a with { LastActive = null })] };
        _store.SaveMachineInfo(session.MachineId, info);
    }

    /// <summary>
    /// Answers a directory request with the machines that the machine of <paramref name="session"/> may see.
    /// </summary>
    public Task HandleListAsync(HubSession session, DirectoryListFrame frame, CancellationToken cancellationToken) =>
        session.Channel.SendAsync(new DirectoryResponseFrame(frame.RequestId, List(session.MachineId)), cancellationToken);

    /// <summary>
    /// Returns the machines that <paramref name="viewerId"/> may see, with the access of <paramref name="viewerId"/> to their roots.
    /// </summary>
    /// <remarks>
    /// The latest activity is omitted, because it is shown to owners and administrators only.
    /// </remarks>
    public IReadOnlyList<DirectoryMachine> List(string viewerId)
    {
        var machines = new List<DirectoryMachine>();
        foreach (string machineId in _store.VisibleMachines(viewerId))
        {
            bool online = _registry.Find(machineId) is not null;
            if (_store.FindMachineInfo(machineId) is not ({ } info, DateTimeOffset reportedAt))
            {
                machines.Add(new DirectoryMachine(machineId, online, [], []));
                continue;
            }

            IReadOnlyList<DirectoryRoot> roots = [.. info.Roots.Select(r => new DirectoryRoot(r.Name, Allows(r.Read, viewerId), Allows(r.Write, viewerId)))];
            machines.Add(new DirectoryMachine(machineId, online, info.Agents, roots, reportedAt));
        }

        return machines;
    }

    /// <summary>
    /// Returns the latest report of <paramref name="machineId"/> with the latest activity of each agent, for its owners and administrators.
    /// </summary>
    public (MachineInfo Info, DateTimeOffset ReportedAt)? Details(string machineId)
    {
        if (_store.FindMachineInfo(machineId) is not ({ } info, DateTimeOffset reportedAt))
        {
            return null;
        }

        IReadOnlyDictionary<string, DateTimeOffset> active = _store.LastActive(machineId);
        MachineInfo detailed = info with { Agents = [.. info.Agents.Select(a => a with { LastActive = active.TryGetValue(a.Name, out DateTimeOffset at) ? at : null })] };
        return (detailed, reportedAt);
    }

    private static bool Allows(IReadOnlyList<string> machines, string machineId) => machines.Contains("*") || machines.Contains(machineId);
}
