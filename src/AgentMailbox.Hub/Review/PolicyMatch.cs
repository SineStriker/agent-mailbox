namespace AgentMailbox.Hub.Review;

/// <summary>
/// The condition of a policy rule. Every field that is not <see langword="null"/> must match.
/// </summary>
internal sealed record PolicyMatch
{
    /// <summary>
    /// The sending machine.
    /// </summary>
    public string? FromMachine { get; init; }

    /// <summary>
    /// The agent name of the sender.
    /// </summary>
    public string? FromAgent { get; init; }

    /// <summary>
    /// An agent name that at least one recipient in scope must have, see <c>docs/Review.md</c> section 3.
    /// </summary>
    public string? ToAgent { get; init; }

    /// <summary>
    /// The message kind, as returned by <see cref="Protocol.Messages.MessageKindText.Format"/>.
    /// </summary>
    public string? Kind { get; init; }

    /// <summary>
    /// The operation, <c>message</c> or <c>fs_write</c>.
    /// </summary>
    public string? Op { get; init; }

    /// <summary>
    /// Returns whether <paramref name="request"/> satisfies every condition.
    /// </summary>
    public bool Matches(PolicyRequest request) =>
        (FromMachine is null || FromMachine == request.FromMachine)
        && (FromAgent is null || FromAgent == request.FromAgent)
        && (ToAgent is null || request.ToAgents.Contains(ToAgent))
        && (Kind is null || Kind == request.Kind)
        && (Op is null || Op == request.Op);
}
