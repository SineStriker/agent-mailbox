using System.Text.RegularExpressions;

namespace AgentMailbox.Protocol.Agents;

/// <summary>
/// The limits of profile fields and reported machine information, see <c>docs/Design.md</c> section 4.1.
/// </summary>
/// <remarks>
/// The daemon checks a profile when an agent registers it. The hub checks the reported information again,
/// because a daemon is not trusted to send only valid content.
/// </remarks>
public static partial class AgentProfileRules
{
    /// <summary>
    /// The longest description, in characters.
    /// </summary>
    public const int MaxDescriptionLength = 200;

    /// <summary>
    /// The longest session identifier, in characters.
    /// </summary>
    public const int MaxSessionLength = 128;

    /// <summary>
    /// The largest number of agents in one report.
    /// </summary>
    public const int MaxAgents = 256;

    /// <summary>
    /// The largest number of roots in one report.
    /// </summary>
    public const int MaxRoots = 64;

    /// <summary>
    /// The largest number of machines that may see one machine.
    /// </summary>
    public const int MaxViewers = 1_024;

    /// <summary>
    /// Returns whether <paramref name="value"/> is a valid harness, harness version, model, daemon version or operating system:
    /// 1 to 64 characters from <c>A-Z a-z 0-9 . _ - /</c>.
    /// </summary>
    public static bool IsToken(string value) => TokenPattern().IsMatch(value);

    /// <summary>
    /// Returns whether <paramref name="value"/> is a valid description.
    /// </summary>
    public static bool IsDescription(string value) => value.Length <= MaxDescriptionLength && !value.Any(char.IsControl);

    /// <summary>
    /// Returns whether <paramref name="value"/> is a valid session identifier.
    /// </summary>
    public static bool IsSession(string value) => value.Length <= MaxSessionLength && !value.Any(char.IsControl);

    /// <summary>
    /// Returns a description of the first invalid field of a report, or <see langword="null"/> if the report is valid.
    /// </summary>
    public static string? Validate(MachineInfo info)
    {
        if (info.Agents.Count > MaxAgents || info.Roots.Count > MaxRoots)
        {
            return $"A report has at most {MaxAgents} agents and {MaxRoots} roots.";
        }

        if (!IsToken(info.DaemonVersion) || !IsToken(info.Os))
        {
            return "The daemon version or the operating system is invalid.";
        }

        foreach (ReportedAgent agent in info.Agents)
        {
            if (!Addressing.Identifier.IsValid(agent.Name)
                || (agent.Harness is not null && !IsToken(agent.Harness))
                || (agent.HarnessVersion is not null && !IsToken(agent.HarnessVersion))
                || (agent.Model is not null && !IsToken(agent.Model))
                || (agent.Description is not null && !IsDescription(agent.Description)))
            {
                return $"The profile of agent '{agent.Name}' is invalid.";
            }
        }

        if (info.Agents.Select(a => a.Name).Distinct(StringComparer.Ordinal).Count() != info.Agents.Count)
        {
            return "An agent appears twice.";
        }

        foreach (ReportedRoot root in info.Roots)
        {
            if (!Addressing.Identifier.IsValid(root.Name)
                || root.Read.Concat(root.Write).Any(m => m != "*" && !Addressing.Identifier.IsValid(m))
                || root.Read.Count + root.Write.Count > 1_024)
            {
                return $"The root '{root.Name}' is invalid.";
            }
        }

        return null;
    }

    [GeneratedRegex("^[A-Za-z0-9._/+-]{1,64}$")]
    private static partial Regex TokenPattern();
}
