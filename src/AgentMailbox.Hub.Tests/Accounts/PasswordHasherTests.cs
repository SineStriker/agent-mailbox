using AgentMailbox.Hub.Accounts;

namespace AgentMailbox.Hub.Tests.Accounts;

public sealed class PasswordHasherTests
{
    private const int FastIterations = 1_000;

    [Fact]
    public void Verify_CorrectPassword_ReturnsTrue()
    {
        string stored = PasswordHasher.Hash("correct horse", FastIterations);

        Assert.True(PasswordHasher.Verify("correct horse", stored));
    }

    [Fact]
    public void Verify_WrongPassword_ReturnsFalse()
    {
        string stored = PasswordHasher.Hash("correct horse", FastIterations);

        Assert.False(PasswordHasher.Verify("correct hors", stored));
        Assert.False(PasswordHasher.Verify("", stored));
    }

    [Fact]
    public void Hash_SamePassword_UsesNewSalt()
    {
        Assert.NotEqual(PasswordHasher.Hash("password", FastIterations), PasswordHasher.Hash("password", FastIterations));
    }

    [Fact]
    public void Hash_DefaultIterations_StoredInForm()
    {
        string stored = PasswordHasher.Hash("password");

        string[] parts = stored.Split('$');
        Assert.Equal(["pbkdf2-sha256", "600000"], parts[..2]);
        Assert.Equal(16, Convert.FromBase64String(parts[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(parts[3]).Length);
        Assert.DoesNotContain("password", stored, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("password")]
    [InlineData("pbkdf2-sha256$1000$AAAA")]
    [InlineData("pbkdf2-sha1$1000$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")]
    [InlineData("pbkdf2-sha256$0$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")]
    [InlineData("pbkdf2-sha256$-5$AAAAAAAAAAAAAAAAAAAAAA==$AAAA")]
    [InlineData("pbkdf2-sha256$1000$not base64$AAAA")]
    public void Verify_MalformedStoredForm_ReturnsFalse(string stored)
    {
        Assert.False(PasswordHasher.Verify("password", stored));
    }
}
