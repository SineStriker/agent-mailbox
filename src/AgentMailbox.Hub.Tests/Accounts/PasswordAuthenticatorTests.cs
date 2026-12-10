using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Storage;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Accounts;

public sealed class PasswordAuthenticatorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-auth-").FullName;
    private readonly HubStore _store;
    private readonly ManualTime _time = new();
    private readonly PasswordAuthenticator _authenticator;

    public PasswordAuthenticatorTests()
    {
        _store = new HubStore(Path.Combine(_dir, "hub.db"));
        Assert.True(_store.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        _authenticator = new PasswordAuthenticator(_store, _time);
    }

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private void Fail(string user, int times)
    {
        for (int i = 0; i < times; i++)
        {
            Assert.Equal(LoginOutcome.Failed, _authenticator.Check(user, "wrong-password"));
        }
    }

    [Fact]
    public void Check_CorrectPassword_Succeeds()
    {
        Assert.Equal(LoginOutcome.Success, _authenticator.Check("alice", "password-a"));
    }

    [Theory]
    [InlineData("alice", "password-b")]
    [InlineData("alice", "")]
    [InlineData("nobody", "password-a")]
    [InlineData("Alice", "password-a")]
    [InlineData("../alice", "password-a")]
    public void Check_WrongCredentials_Fails(string user, string password)
    {
        Assert.Equal(LoginOutcome.Failed, _authenticator.Check(user, password));
    }

    [Fact]
    public void Check_OverlongPassword_Fails()
    {
        Assert.Equal(LoginOutcome.Failed, _authenticator.Check("alice", new string('x', 1025)));
    }

    [Fact]
    public void Check_AfterMaxFailures_LocksEvenTheCorrectPassword()
    {
        Fail("alice", PasswordAuthenticator.MaxConsecutiveFailures);

        Assert.Equal(LoginOutcome.Locked, _authenticator.Check("alice", "password-a"));
        _time.Advance(PasswordAuthenticator.LockDuration - TimeSpan.FromSeconds(1));
        Assert.Equal(LoginOutcome.Locked, _authenticator.Check("alice", "password-a"));
    }

    [Fact]
    public void Check_AfterLockExpires_Succeeds()
    {
        Fail("alice", PasswordAuthenticator.MaxConsecutiveFailures);
        _time.Advance(PasswordAuthenticator.LockDuration);

        Assert.Equal(LoginOutcome.Success, _authenticator.Check("alice", "password-a"));
    }

    [Fact]
    public void Check_SuccessResetsFailureCount()
    {
        Fail("alice", PasswordAuthenticator.MaxConsecutiveFailures - 1);
        Assert.Equal(LoginOutcome.Success, _authenticator.Check("alice", "password-a"));
        Fail("alice", PasswordAuthenticator.MaxConsecutiveFailures - 1);

        Assert.Equal(LoginOutcome.Success, _authenticator.Check("alice", "password-a"));
    }

    [Fact]
    public void Check_LockOfOneUser_DoesNotAffectOthers()
    {
        Assert.True(_store.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Fail("alice", PasswordAuthenticator.MaxConsecutiveFailures);

        Assert.Equal(LoginOutcome.Success, _authenticator.Check("bob", "password-b"));
    }

    [Fact]
    public void Check_UnknownUser_IsLockedLikeAnExistingUser()
    {
        Fail("nobody", PasswordAuthenticator.MaxConsecutiveFailures);

        Assert.Equal(LoginOutcome.Locked, _authenticator.Check("nobody", "password-a"));
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }
}
