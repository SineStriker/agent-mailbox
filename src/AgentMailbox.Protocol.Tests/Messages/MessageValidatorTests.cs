using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Tests.Messages;

public sealed class MessageValidatorTests
{
    private static MailMessage Valid()
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Subject = "Implement the loader",
            Body = "body",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    [Fact]
    public void Validate_ValidMessage_ReturnsNull()
    {
        Assert.Null(MessageValidator.Validate(Valid()));
    }

    [Fact]
    public void Validate_NoPrimaryRecipient_ReturnsViolation()
    {
        Assert.NotNull(MessageValidator.Validate(Valid() with { To = [] }));
    }

    [Fact]
    public void Validate_TooManyRecipients_ReturnsViolation()
    {
        AgentAddress[] cc = Enumerable.Range(0, ProtocolConstants.MaxRecipients).Select(i => new AgentAddress($"a{i}", "ws1")).ToArray();

        Assert.NotNull(MessageValidator.Validate(Valid() with { Cc = cc }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("two\nlines")]
    public void Validate_BadSubject_ReturnsViolation(string subject)
    {
        Assert.NotNull(MessageValidator.Validate(Valid() with { Subject = subject }));
    }

    [Fact]
    public void Validate_LongSubject_ReturnsViolation()
    {
        Assert.NotNull(MessageValidator.Validate(Valid() with { Subject = new string('x', ProtocolConstants.MaxSubjectLength + 1) }));
    }

    [Fact]
    public void Validate_LargeBody_ReturnsViolation()
    {
        Assert.NotNull(MessageValidator.Validate(Valid() with { Body = new string('x', ProtocolConstants.MaxBodyBytes + 1) }));
    }

    [Fact]
    public void Validate_MalformedInReplyTo_ReturnsViolation()
    {
        Assert.NotNull(MessageValidator.Validate(Valid() with { InReplyTo = "not-an-id" }));
    }
}
