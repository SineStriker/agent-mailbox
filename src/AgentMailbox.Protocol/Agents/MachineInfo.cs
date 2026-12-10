namespace AgentMailbox.Protocol.Agents;

/// <summary>
/// The information that a daemon reports about its machine, see <c>docs/Design.md</c> section 4.2.
/// </summary>
/// <param name="Agents">The agents with a profile or a wake command.</param>
/// <param name="Roots">The roots, without their local paths.</param>
/// <param name="DaemonVersion">The version of <c>mailboxd</c>.</param>
/// <param name="Os">The runtime identifier of the machine, for example <c>linux-x64</c>.</param>
public sealed record MachineInfo(IReadOnlyList<ReportedAgent> Agents, IReadOnlyList<ReportedRoot> Roots, string DaemonVersion, string Os);

/// <summary>
/// The reported fields of the profile of an agent.
/// </summary>
/// <param name="Name">The agent name.</param>
/// <param name="Harness">The harness, see <see cref="AgentProfile.Harness"/>.</param>
/// <param name="HarnessVersion">The version of the harness.</param>
/// <param name="Model">The model.</param>
/// <param name="Description">The description.</param>
/// <param name="Wake">Whether the agent has a wake command. The command itself is not reported.</param>
/// <param name="RegisteredAt">The time of the registration of the profile.</param>
/// <param name="UpdatedAt">The time of the latest change of the profile.</param>
/// <param name="LastActive">The latest time at which the agent sent a message or marked one read. Set by the hub for owners and administrators only.</param>
public sealed record ReportedAgent(
    string Name,
    string? Harness = null,
    string? HarnessVersion = null,
    string? Model = null,
    string? Description = null,
    bool Wake = false,
    DateTimeOffset? RegisteredAt = null,
    DateTimeOffset? UpdatedAt = null,
    DateTimeOffset? LastActive = null);

/// <summary>
/// A root as reported by its machine, without the local path.
/// </summary>
/// <param name="Name">The root name.</param>
/// <param name="Read">The machines that may read, or <c>*</c>.</param>
/// <param name="Write">The machines that may write, or <c>*</c>.</param>
/// <param name="AllowRemove">Whether machines with write access may delete files.</param>
public sealed record ReportedRoot(string Name, IReadOnlyList<string> Read, IReadOnlyList<string> Write, bool AllowRemove);

/// <summary>
/// A machine in the directory of another machine.
/// </summary>
/// <param name="Machine">The machine identifier.</param>
/// <param name="Online">Whether the daemon of the machine is connected.</param>
/// <param name="Agents">The agents, without <see cref="ReportedAgent.LastActive"/>.</param>
/// <param name="Roots">The roots and the access of the asking machine.</param>
/// <param name="ReportedAt">The time of the latest report, or <see langword="null"/> if the machine never reported. Omitted from JSON if <see langword="null"/>.</param>
public sealed record DirectoryMachine(string Machine, bool Online, IReadOnlyList<ReportedAgent> Agents, IReadOnlyList<DirectoryRoot> Roots, DateTimeOffset? ReportedAt = null);

/// <summary>
/// A root in the directory, with the access of the asking machine according to the report of the root's machine.
/// </summary>
public sealed record DirectoryRoot(string Name, bool Read, bool Write);
