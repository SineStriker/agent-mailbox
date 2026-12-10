using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Protocol.Tests.Addressing;

public sealed class IdentifierTests
{
    [Theory]
    [InlineData("a")]
    [InlineData("ws1")]
    [InlineData("home-bob")]
    [InlineData("0")]
    [InlineData("abcdefghijklmnopqrstuvwxyz012345")]
    public void IsValid_Allowed_ReturnsTrue(string value)
    {
        Assert.True(Identifier.IsValid(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-a")]
    [InlineData("A")]
    [InlineData("a_b")]
    [InlineData("a.b")]
    [InlineData("a/b")]
    [InlineData("..")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123456")]
    public void IsValid_Disallowed_ReturnsFalse(string value)
    {
        Assert.False(Identifier.IsValid(value));
    }
}
