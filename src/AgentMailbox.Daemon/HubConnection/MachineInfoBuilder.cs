using System.Reflection;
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
    /// The number of characters of the commit that the reported version keeps.
    /// </summary>
    internal const int CommitLength = 12;

    /// <summary>
    /// Returns the version of the daemon, for example <c>1.0.0+f5555a668cb9</c>.
    /// </summary>
    internal static string DaemonVersion() =>
        Version(typeof(MachineInfoBuilder).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            typeof(MachineInfoBuilder).Assembly.GetName().Version);

    /// <summary>
    /// Returns <paramref name="informational"/> with the commit after <c>+</c> shortened to <see cref="CommitLength"/> characters,
    /// or <paramref name="fallback"/> as major.minor.build if there is no informational version.
    /// </summary>
    internal static string Version(string? informational, Version? fallback)
    {
        if (string.IsNullOrEmpty(informational))
        {
            return fallback?.ToString(3) ?? "0.0.0";
        }

        int plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 || informational.Length - plus - 1 <= CommitLength ? informational : informational[..(plus + 1 + CommitLength)];
    }
}
