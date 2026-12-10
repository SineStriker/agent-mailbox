namespace AgentMailbox.Protocol.Agents;

/// <summary>
/// The profile that an agent registers with its daemon, see <c>docs/Design.md</c> section 4.1.
/// </summary>
/// <remarks>
/// The agent writes the profile itself, therefore the profile is shown but never used for a decision.
/// <see cref="Workdir"/> and <see cref="Session"/> stay on the machine.
/// Unset fields are omitted from JSON, therefore each of them has a default value.
/// </remarks>
/// <param name="RegisteredAt">The time of the first registration.</param>
/// <param name="UpdatedAt">The time of the latest change.</param>
/// <param name="Harness">The program that runs the agent, for example <c>claude-code</c>.</param>
/// <param name="HarnessVersion">The version of the harness.</param>
/// <param name="Model">The model of the agent.</param>
/// <param name="Description">One sentence about the duties of the agent.</param>
/// <param name="Workdir">The absolute working directory of the agent. Not reported to the hub.</param>
/// <param name="Session">The session identifier of the agent. Not reported to the hub.</param>
public sealed record AgentProfile(
    DateTimeOffset RegisteredAt,
    DateTimeOffset UpdatedAt,
    string? Harness = null,
    string? HarnessVersion = null,
    string? Model = null,
    string? Description = null,
    string? Workdir = null,
    string? Session = null);
