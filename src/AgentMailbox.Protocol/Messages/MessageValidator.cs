using System.Text;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Checks the limits of <see cref="ProtocolConstants"/> on a message.
/// </summary>
/// <remarks>
/// The sending daemon checks a message before it queues the message, and the hub checks the message
/// again on submission because the hub does not trust the daemon.
/// </remarks>
public static class MessageValidator
{
    /// <summary>
    /// Validates <paramref name="message"/>.
    /// </summary>
    /// <returns>A description of the first violation, or <see langword="null"/> if the message is valid.</returns>
    public static string? Validate(MailMessage message)
    {
        if (!MessageId.IsValid(message.Id))
        {
            return "The message identifier is not a valid ULID.";
        }

        if (!MessageId.IsValid(message.Thread))
        {
            return "The thread identifier is not a valid ULID.";
        }

        if (message.InReplyTo is not null && !MessageId.IsValid(message.InReplyTo))
        {
            return "The in_reply_to identifier is not a valid ULID.";
        }

        if (message.To.Count == 0)
        {
            return "The message has no primary recipient.";
        }

        if (message.To.Count + message.Cc.Count > ProtocolConstants.MaxRecipients)
        {
            return $"The message has more than {ProtocolConstants.MaxRecipients} recipients.";
        }

        if (string.IsNullOrWhiteSpace(message.Subject))
        {
            return "The subject is empty.";
        }

        if (message.Subject.Length > ProtocolConstants.MaxSubjectLength)
        {
            return $"The subject exceeds {ProtocolConstants.MaxSubjectLength} characters.";
        }

        if (message.Subject.Contains('\n') || message.Subject.Contains('\r'))
        {
            return "The subject contains a line break.";
        }

        if (Encoding.UTF8.GetByteCount(message.Body) > ProtocolConstants.MaxBodyBytes)
        {
            return $"The body exceeds {ProtocolConstants.MaxBodyBytes} bytes.";
        }

        return null;
    }
}
