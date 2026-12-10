namespace AgentMailbox.Hub.Review;

/// <summary>
/// The policy of one review stage: ordered rules and a default mode.
/// </summary>
internal sealed record PolicySet
{
    /// <summary>
    /// The mode that applies if no rule matches.
    /// </summary>
    public ReviewMode Default { get; set; } = ReviewMode.Auto;

    /// <summary>
    /// The rules in order. The first matching rule applies.
    /// </summary>
    public IReadOnlyList<PolicyRule> Rules { get; set; } = [];

    /// <summary>
    /// Returns the mode that applies to <paramref name="request"/>.
    /// </summary>
    public ReviewMode Evaluate(PolicyRequest request) =>
        Rules.FirstOrDefault(rule => rule.Match.Matches(request))?.Policy ?? Default;
}
