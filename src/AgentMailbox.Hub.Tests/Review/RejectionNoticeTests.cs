using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Hub.Tests.Review;

public sealed class RejectionNoticeTests
{
    private static MailMessage Original(string subject = "Delete the cache")
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = MessageId.New(),
            From = AgentAddress.Parse("dsh@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Kind = MessageKind.Task,
            Subject = subject,
            Body = "body",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    [Fact]
    public void Create_AddressesSenderInSameThread()
    {
        MailMessage original = Original();

        MailMessage notice = RejectionNotice.Create(original, ReviewStage.Inbound, "gpu2", "bob", "Not on this machine.", DateTimeOffset.UtcNow);

        Assert.Equal("review@hub", notice.From.ToString());
        Assert.Equal([original.From], notice.To);
        Assert.Equal(original.Thread, notice.Thread);
        Assert.Equal(original.Id, notice.InReplyTo);
        Assert.Equal(MessageKind.Message, notice.Kind);
        Assert.Equal("Rejected: Delete the cache", notice.Subject);
        Assert.Contains($"The inbound review of machine gpu2 rejected message {original.Id}.", notice.Body, StringComparison.Ordinal);
        Assert.Contains("Reviewer: bob", notice.Body, StringComparison.Ordinal);
        Assert.Contains("Not on this machine.", notice.Body, StringComparison.Ordinal);
        Assert.Null(MessageValidator.Validate(notice));
    }

    [Fact]
    public void Create_EmptyComment_StatesNoComment()
    {
        MailMessage notice = RejectionNotice.Create(Original(), ReviewStage.Outbound, "ws1", "alice", "", DateTimeOffset.UtcNow);

        Assert.EndsWith("(no comment)", notice.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_LongSubject_IsTruncatedToLimit()
    {
        MailMessage notice = RejectionNotice.Create(
            Original(new string('x', ProtocolConstants.MaxSubjectLength)), ReviewStage.Outbound, "ws1", "alice", "", DateTimeOffset.UtcNow);

        Assert.Equal(ProtocolConstants.MaxSubjectLength, notice.Subject.Length);
        Assert.Null(MessageValidator.Validate(notice));
    }
}
