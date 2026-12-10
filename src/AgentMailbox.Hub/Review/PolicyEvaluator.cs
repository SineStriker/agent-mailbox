using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Applies the stored review policies of the machines involved in a message.
/// </summary>
internal sealed class PolicyEvaluator
{
    private readonly HubStore _store;
    private readonly ILogger<PolicyEvaluator> _logger;

    /// <summary>
    /// Initializes an evaluator that reads policies from <paramref name="store"/>.
    /// </summary>
    public PolicyEvaluator(HubStore store, ILogger<PolicyEvaluator> logger)
    {
        _store = store;
        _logger = logger;
    }

    /// <summary>
    /// Returns whether the outbound policy of the sending machine holds <paramref name="message"/> for review.
    /// </summary>
    public bool RequiresOutboundReview(MailMessage message)
    {
        var request = new PolicyRequest(
            message.From.Machine,
            message.From.Agent,
            message.AllRecipients().Select(r => r.Agent).ToHashSet(StringComparer.Ordinal),
            MessageKindText.Format(message.Kind),
            PolicyRequest.MessageOp);
        return Load(message.From.Machine).Outbound.Evaluate(request) == ReviewMode.Review;
    }

    /// <summary>
    /// Returns the recipient machines whose inbound policy holds <paramref name="message"/> for review.
    /// </summary>
    public IReadOnlySet<string> InboundReviewMachines(MailMessage message)
    {
        var machines = new HashSet<string>(StringComparer.Ordinal);
        foreach (IGrouping<string, string> group in message.AllRecipients().GroupBy(r => r.Machine, r => r.Agent))
        {
            var request = new PolicyRequest(
                message.From.Machine,
                message.From.Agent,
                group.ToHashSet(StringComparer.Ordinal),
                MessageKindText.Format(message.Kind),
                PolicyRequest.MessageOp);
            if (Load(group.Key).Inbound.Evaluate(request) == ReviewMode.Review)
            {
                machines.Add(group.Key);
            }
        }

        return machines;
    }

    /// <summary>
    /// Returns which review stages a file write request of <paramref name="agent"/> on <paramref name="source"/> to <paramref name="target"/> requires.
    /// </summary>
    /// <remarks>
    /// A write request has no recipient agent and no message kind, therefore a rule that matches
    /// <c>to_agent</c> or <c>kind</c> never matches it.
    /// </remarks>
    public (bool Outbound, bool Inbound) FileWriteReview(string source, string agent, string target)
    {
        var request = new PolicyRequest(source, agent, new HashSet<string>(StringComparer.Ordinal), "", PolicyRequest.FileWriteOp);
        return (Load(source).Outbound.Evaluate(request) == ReviewMode.Review, Load(target).Inbound.Evaluate(request) == ReviewMode.Review);
    }

    private ReviewPolicy Load(string machineId)
    {
        string? json = _store.GetPolicy(machineId);
        if (json is null)
        {
            return ReviewPolicy.AllAuto;
        }

        try
        {
            return ReviewPolicy.Parse(json);
        }
        catch (FormatException ex)
        {
            // A stored policy is validated when it is set. If it cannot be read anyway, every request is
            // held for review because passing it would bypass the review the owner configured.
            _logger.LogError("The policy of {Machine} is unreadable, holding all requests for review: {Reason}", machineId, ex.Message);
            return ReviewPolicy.AllReview;
        }
    }
}
