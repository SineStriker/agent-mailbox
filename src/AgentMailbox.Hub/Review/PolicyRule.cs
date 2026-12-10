namespace AgentMailbox.Hub.Review;

/// <summary>
/// A rule of a policy set: the mode that applies if the condition matches.
/// </summary>
internal sealed record PolicyRule
{
    /// <summary>
    /// The condition. An empty condition matches every request.
    /// </summary>
    public PolicyMatch Match { get; set; } = new();

    /// <summary>
    /// The mode that applies if <see cref="Match"/> matches.
    /// </summary>
    public required ReviewMode Policy { get; init; }
}
