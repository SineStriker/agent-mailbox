using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.ConsoleApi;
using AgentMailbox.Hub.Storage;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.ConsoleApi;

public sealed class ConsoleSessionStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-sessions-").FullName;
    private readonly HubStore _store;
    private readonly ManualTime _time = new();
    private readonly ConsoleSessionStore _sessions;

    public ConsoleSessionStoreTests()
    {
        _store = new HubStore(Path.Combine(_dir, "hub.db"));
        Assert.True(_store.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        _sessions = new ConsoleSessionStore(_store, _time);
    }

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private string Login(string lifetime = "1d") => _sessions.Create("alice", lifetime)?.Token ?? throw new InvalidOperationException("No session.");

    [Fact]
    public void Find_ReturnsTheSessionOfTheToken()
    {
        string token = Login();

        Assert.Equal("alice", _sessions.Find(token)?.User);
        Assert.Null(_sessions.Find(token + "x"));
        Assert.Null(_sessions.Find(""));
    }

    [Fact]
    public void Create_ReturnsDistinctUnguessableTokens()
    {
        string first = Login();
        string second = Login();

        Assert.NotEqual(first, second);
        Assert.True(first.Length >= 43);
    }

    [Fact]
    public void Create_UnknownUser_ReturnsNull()
    {
        Assert.Null(_sessions.Create("nobody"));
    }

    [Theory]
    [InlineData("1d", 1)]
    [InlineData("7d", 7)]
    [InlineData("30d", 30)]
    public void Find_EndsAfterChosenLifetimeAndNotBefore(string lifetime, int days)
    {
        string token = Login(lifetime);

        // Without requests in between: the lifetime does not depend on activity.
        _time.Advance(TimeSpan.FromDays(days) - TimeSpan.FromSeconds(1));
        Assert.NotNull(_sessions.Find(token));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(_sessions.Find(token));
    }

    [Fact]
    public void Find_PermanentSession_DoesNotEnd()
    {
        string token = Login("never");

        _time.Advance(TimeSpan.FromDays(3650));

        Assert.Null(_sessions.Find(token)!.ExpiresAt);
    }

    [Fact]
    public void Create_UnknownLifetime_Throws()
    {
        Assert.Throws<ArgumentException>(() => _sessions.Create("alice", "1y"));
        Assert.False(ConsoleSessionStore.IsLifetime("1y"));
    }

    [Fact]
    public void Session_SurvivesRestartAndDatabaseHoldsNoToken()
    {
        string token = Login("7d");

        using (var reopened = new HubStore(Path.Combine(_dir, "hub.db")))
        {
            Assert.Equal("alice", new ConsoleSessionStore(reopened, _time).Find(token)?.User);
        }

        // The database file and its journal hold the hash of the token, never the token.
        foreach (string file in Directory.GetFiles(_dir))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
            Assert.DoesNotContain(token, reader.ReadToEnd(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void IsConfirmed_ForFifteenMinutesAfterLoginOrConfirmation()
    {
        string token = Login("never");
        Assert.True(_sessions.IsConfirmed(_sessions.Find(token)!));

        _time.Advance(ConsoleSessionStore.ConfirmationWindow - TimeSpan.FromSeconds(1));
        Assert.True(_sessions.IsConfirmed(_sessions.Find(token)!));
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_sessions.IsConfirmed(_sessions.Find(token)!));

        _sessions.Confirm(_sessions.Find(token)!);
        Assert.True(_sessions.IsConfirmed(_sessions.Find(token)!));
    }

    [Fact]
    public void Confirm_AppliesOnlyToItsSession()
    {
        string first = Login("never");
        string second = Login("never");
        _time.Advance(ConsoleSessionStore.ConfirmationWindow);

        _sessions.Confirm(_sessions.Find(first)!);

        Assert.True(_sessions.IsConfirmed(_sessions.Find(first)!));
        Assert.False(_sessions.IsConfirmed(_sessions.Find(second)!));
    }

    [Fact]
    public void List_AndRemoveById_AffectOnlyTheUser()
    {
        Assert.True(_store.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        string alice = Login();
        string bob = _sessions.Create("bob")!.Value.Token;
        string bobId = _sessions.Find(bob)!.Id;

        Assert.Single(_sessions.List("alice"));
        Assert.False(_sessions.RemoveById("alice", bobId));
        Assert.NotNull(_sessions.Find(bob));

        Assert.True(_sessions.RemoveById("alice", _sessions.Find(alice)!.Id));
        Assert.Null(_sessions.Find(alice));
        Assert.Equal(ConsoleSessionStore.IdLength, bobId.Length);
    }

    [Fact]
    public void List_OmitsExpiredSessions()
    {
        Login("1d");
        Login("7d");
        _time.Advance(TimeSpan.FromDays(2));

        Assert.Single(_sessions.List("alice"));
    }

    [Fact]
    public void Create_KeepsTruncatedClientWithoutControlCharacters()
    {
        string client = "Browser\n" + new string('x', 500);

        ConsoleSession session = _sessions.Create("alice", "1d", client)!.Value.Session;

        Assert.Equal(ConsoleSessionStore.MaxClientLength, session.Client.Length);
        Assert.DoesNotContain('\n', session.Client);
    }

    [Fact]
    public void Find_AfterPasswordChange_ReturnsNull()
    {
        string token = Login();
        Assert.True(_store.SetPassword("alice", PasswordHasher.Hash("password-new", 1_000)));

        Assert.Null(_sessions.Find(token));
    }

    [Fact]
    public void Find_AfterUserRemoval_ReturnsNull()
    {
        // alice is the root, which is never removed, so the test removes a second user.
        Assert.True(_store.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        string token = _sessions.Create("bob", "1d")?.Token ?? throw new InvalidOperationException("No session.");
        Assert.True(_store.RemoveUser("bob"));

        Assert.Null(_sessions.Find(token));
    }

    [Fact]
    public void Remove_EndsTheSession()
    {
        string token = Login();
        string other = Login();

        _sessions.Remove(token);

        Assert.Null(_sessions.Find(token));
        Assert.NotNull(_sessions.Find(other));
    }
}
