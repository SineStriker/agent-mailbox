namespace AgentMailbox.Foundation.Text.Tests;

public sealed class UlidTests
{
    [Fact]
    public void New_ReturnsValidIdentifier()
    {
        string id = Ulid.New();

        Assert.Equal(Ulid.Length, id.Length);
        Assert.True(Ulid.IsValid(id));
    }

    [Fact]
    public void New_SortsByTime()
    {
        string earlier = Ulid.New(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_000));
        string later = Ulid.New(DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_001));

        Assert.True(string.CompareOrdinal(earlier, later) < 0);
    }

    [Fact]
    public void New_EncodesTimestampInFirstTenCharacters()
    {
        // 0 milliseconds encodes as ten zero digits.
        string id = Ulid.New(DateTimeOffset.UnixEpoch);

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
        Assert.False(Ulid.IsValid(value));
    }
}
