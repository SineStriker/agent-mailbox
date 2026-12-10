using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// A message as submitted, with the delivery status of each recipient.
/// </summary>
internal sealed record StoredMessage(MailMessage Message, DateTimeOffset SubmittedAt, IReadOnlyList<StoredRecipient> Recipients);

/// <summary>
/// The delivery status of one recipient of a message.
/// </summary>
internal sealed record StoredRecipient(string Address, string Machine, string Status, DateTimeOffset UpdatedAt);
