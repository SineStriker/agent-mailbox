using System.Runtime.InteropServices;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Daemon.Storage;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Daemon.HubConnection;

/// <summary>
/// Builds the information that the daemon reports to the hub, see <c>docs/Design.md</c> section 4.2.
/// </summary>
/// <remarks>
/// The report contains no local path, working directory, session or wake command.
/// </remarks>
internal static class MachineInfoBuilder
{
    /// <summary>
    /// Returns the information about the machine of <paramref name="config"/>.
    /// </summary>
    public static MachineInfo Build(DaemonConfig config, DaemonStore store)
    {
        IReadOnlyList<ReportedRoot> roots = [.. (config.Roots ?? []).Select(Report)];
        return new MachineInfo(store.ReportedAgents(), roots, DaemonVersion(), RuntimeInformation.RuntimeIdentifier);
    }

    private static ReportedRoot Report(RootOptions root) => new(root.Name, [.. root.Read], [.. root.Write], root.AllowRemove);

    /// <summary>
    /// Returns the version of the daemon as major.minor.build, which the hub accepts as a version.
    /// </summary>
    private static string DaemonVersion() => typeof(MachineInfoBuilder).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
}
