using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// A review item: one message waiting for, or decided in, one review stage on one machine.
/// </summary>
/// <param name="Id">The ULID of the item.</param>
/// <param name="Stage">The review stage.</param>
/// <param name="Machine">The machine whose owners decide the item.</param>
/// <param name="Status">The state: <c>pending</c>, <c>approved</c> or <c>rejected</c>.</param>
/// <param name="Content">The message as presented for review.</param>
/// <param name="Edited">The message as approved after editing, or <see langword="null"/> if it was not edited.</param>
/// <param name="DecidedBy">The user who decided the item, or <see langword="null"/> if it is pending.</param>
/// <param name="Comment">The rejection comment, or <see langword="null"/>.</param>
/// <param name="CreatedAt">The time the item was created.</param>
internal sealed record ReviewItem(
    string Id,
    ReviewStage Stage,
    string Machine,
    string Status,
    MailMessage Content,
    MailMessage? Edited,
    string? DecidedBy,
    string? Comment,
    DateTimeOffset CreatedAt)
{
    /// <summary>
    /// The state of an item that waits for a decision.
    /// </summary>
    public const string Pending = "pending";

    /// <summary>
    /// The state of an approved item.
    /// </summary>
    public const string Approved = "approved";

    /// <summary>
    /// The state of a rejected item.
    /// </summary>
    public const string Rejected = "rejected";

    /// <summary>
    /// Returns the form of the item presented to owners.
    /// </summary>
    /// <summary>
    /// The identifier of the held file write, or <see langword="null"/> if the item reviews a message.
    /// </summary>
    public string? WriteId { get; init; }

    public ReviewEntry ToEntry() => new(Id, Stage, Machine, Content, CreatedAt);
}
