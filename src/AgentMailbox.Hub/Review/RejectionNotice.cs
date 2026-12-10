using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Builds the system message that informs the sending agent of a rejection, see <c>docs/Review.md</c> section 6.
/// </summary>
internal static class RejectionNotice
{
    /// <summary>
    /// The sender address of rejection notices, <c>review@hub</c>.
    /// </summary>
    public static AgentAddress Sender { get; } = new(ProtocolConstants.ReviewAgent, ProtocolConstants.HubMachineId);

    /// <summary>
    /// Returns the notice for <paramref name="original"/>, addressed to its sender.
    /// </summary>
    /// <param name="original">The rejected message as submitted.</param>
    /// <param name="stage">The review stage that rejected the message.</param>
    /// <param name="machine">The machine whose owner rejected the message.</param>
    /// <param name="reviewer">The user who rejected the message.</param>
    /// <param name="comment">The rejection comment. May be empty.</param>
    /// <param name="now">The creation time of the notice.</param>
    public static MailMessage Create(MailMessage original, ReviewStage stage, string machine, string reviewer, string comment, DateTimeOffset now)
    {
        string subject = "Rejected: " + original.Subject;
        if (subject.Length > ProtocolConstants.MaxSubjectLength)
        {
            subject = subject[..ProtocolConstants.MaxSubjectLength];
        }

        string body = $"""
            The {ReviewStageText.Format(stage)} review of machine {machine} rejected message {original.Id}.
            Reviewer: {reviewer}

            {(comment.Length == 0 ? "(no comment)" : comment)}
            """;
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = original.Thread,
            InReplyTo = original.Id,
            From = Sender,
            To = [original.From],
            Kind = MessageKind.Message,
            Subject = subject,
            Body = body.ReplaceLineEndings("\n"),
            CreatedAt = now,
        };
    }
}
