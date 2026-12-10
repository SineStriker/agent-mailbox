namespace AgentMailbox.Hub.Review;

/// <summary>
/// The changes an owner makes before approving a message. Only the subject and the body can change, see <c>docs/Review.md</c> section 5.
/// </summary>
/// <param name="Subject">The new subject, or <see langword="null"/> to keep the subject.</param>
/// <param name="Body">The new body, or <see langword="null"/> to keep the body.</param>
internal sealed record MessageEdit(string? Subject, string? Body);
