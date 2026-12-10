namespace AgentMailbox.Hub.Review;

/// <summary>
/// The result of a review action.
/// </summary>
/// <param name="Outcome">The outcome.</param>
/// <param name="Detail">A description of an <see cref="ReviewOutcome.Invalid"/> outcome, or <see langword="null"/>.</param>
internal sealed record ReviewResult(ReviewOutcome Outcome, string? Detail = null);
