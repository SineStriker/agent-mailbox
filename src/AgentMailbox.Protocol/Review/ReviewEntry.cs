using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Review;

/// <summary>
/// A pending review item as presented to an owner.
/// </summary>
/// <param name="ItemId">The identifier of the review item.</param>
/// <param name="Stage">The review stage.</param>
/// <param name="Machine">The machine whose owners decide the item.</param>
/// <param name="Message">The message as presented for review.</param>
/// <param name="CreatedAt">The time the item was created.</param>
public sealed record ReviewEntry(string ItemId, ReviewStage Stage, string Machine, MailMessage Message, DateTimeOffset CreatedAt);
