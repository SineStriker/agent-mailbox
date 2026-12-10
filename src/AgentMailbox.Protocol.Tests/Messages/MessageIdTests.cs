using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Tests.Messages;

public sealed class MessageIdTests
{
    [Fact]
    public void New_ReturnsValidIdentifier()
    {
        string id = MessageId.New();

        Assert.Equal(MessageId.Length, id.Length);
        Assert.True(MessageId.IsValid(id));
    }

    [Fact]
    public void New_SortsByTime()
    {
        string earlier = MessageId.New(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000));
        string later = MessageId.New(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_001));

        Assert.True(string.CompareOrdinal(earlier, later) < 0);
    }

    [Fact]
    public void New_EncodesTimestampInFirstTenCharacters()
    {
        // 0 milliseconds encodes as ten zero digits.
        string id = MessageId.New(DateTimeOffset.UnixEpoch);

        Assert.StartsWith("0000000000", id, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("01JF3Z")]
    [InlineData("01jf3zabcdefghjkmnpqrstvwx")]
    [InlineData("01JF3ZABCDEFGHJKMNPQRSTVWI")]
    [InlineData("81JF3ZABCDEFGHJKMNPQRSTVWX")]
    public void IsValid_Malformed_ReturnsFalse(string value)
    {
        Assert.False(MessageId.IsValid(value));
    }
}
