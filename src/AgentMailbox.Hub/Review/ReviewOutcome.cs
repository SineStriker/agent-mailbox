namespace AgentMailbox.Hub.Review;

/// <summary>
/// Specifies the result of a review action.
/// </summary>
internal enum ReviewOutcome
{
    /// <summary>
    /// The action took effect.
    /// </summary>
    Done,

    /// <summary>
    /// The item does not exist or the user is not an owner of its machine.
    /// </summary>
    /// <remarks>
    /// Both cases share one outcome so that a user cannot learn which items exist on machines the user does not own.
    /// </remarks>
    NotFound,

    /// <summary>
    /// Another action decided the item first.
    /// </summary>
    AlreadyDecided,

    /// <summary>
    /// The edit or the comment violates a limit.
    /// </summary>
    Invalid,
}
