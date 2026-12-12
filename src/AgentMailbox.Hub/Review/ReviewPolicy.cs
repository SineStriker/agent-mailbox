using System.Text.Json;

using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// The review policy of one machine, as specified in <c>docs/Design.md</c> section 7.2.
/// </summary>
internal sealed record ReviewPolicy
{
    /// <summary>
    /// The policy that passes every request without review. It applies to a machine without a stored policy.
    /// </summary>
    public static ReviewPolicy AllAuto { get; } = new();

    /// <summary>
    /// The policy that holds every request for review. It applies if a stored policy cannot be read.
    /// </summary>
    public static ReviewPolicy AllReview { get; } = new()
    {
        Outbound = new PolicySet { Default = ReviewMode.Review },
        Inbound = new PolicySet { Default = ReviewMode.Review },
    };

    /// <summary>
    /// The policy of messages and file writes that leave the machine.
    /// </summary>
    public PolicySet Outbound { get; set; } = new();

    /// <summary>
    /// The policy of file writes that reach the machine. Incoming messages pass no review, see <c>docs/Design.md</c> section 7.1.
    /// </summary>
    public PolicySet Inbound { get; set; } = new();

    /// <summary>
    /// Parses and validates a policy document. Comments and trailing commas are accepted.
    /// </summary>
    /// <exception cref="FormatException">Thrown if the document is malformed, contains an unknown field or an invalid value.</exception>
    public static ReviewPolicy Parse(string json)
    {
        ReviewPolicy policy = Deserialize(json);
        Validate(policy.Outbound, "outbound");
        Validate(policy.Inbound, "inbound");
        for (int i = 0; i < policy.Inbound.Rules.Count; i++)
        {
            if (MatchesMessagesOnly(policy.Inbound.Rules[i].Match))
            {
                throw new FormatException(
                    $"inbound.rules[{i}].match can match only messages. The inbound policy applies only to file writes: use op fs_write, and neither to_agent nor kind.");
            }
        }

        return policy;
    }

    /// <summary>
    /// Returns the canonical JSON form of this policy.
    /// </summary>
    public string ToJson() => JsonSerializer.Serialize(this, ReviewPolicyJsonContext.Default.ReviewPolicy);

    private static ReviewPolicy Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize(json, ReviewPolicyJsonContext.Default.ReviewPolicy) ?? throw new FormatException("The policy is empty.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"The policy is invalid: {ex.Message}", ex);
        }
    }

    // A file write has no recipient agent and no message kind, therefore such a rule never matches a write.
    private static bool MatchesMessagesOnly(PolicyMatch match) =>
        match.ToAgent is not null || match.Kind is not null || match.Op == PolicyRequest.MessageOp;

    private static void Validate(PolicySet set, string stage)
    {
        for (int i = 0; i < set.Rules.Count; i++)
        {
            PolicyMatch match = set.Rules[i].Match;
            string where = $"{stage}.rules[{i}].match";
            CheckIdentifier(match.FromMachine, $"{where}.from_machine");
            CheckIdentifier(match.FromAgent, $"{where}.from_agent");
            CheckIdentifier(match.ToAgent, $"{where}.to_agent");
            if (match.Kind is not null && MessageKindText.TryParse(match.Kind) is null)
            {
                throw new FormatException($"{where}.kind '{match.Kind}' is not one of message, task, result or question.");
            }

            if (match.Op is not null and not (PolicyRequest.MessageOp or PolicyRequest.FileWriteOp))
            {
                throw new FormatException($"{where}.op '{match.Op}' is not one of message or fs_write.");
            }
        }
    }

    private static void CheckIdentifier(string? value, string where)
    {
        if (value is not null && !Identifier.IsValid(value))
        {
            throw new FormatException($"{where} '{value}' is not a valid identifier.");
        }
    }
}
