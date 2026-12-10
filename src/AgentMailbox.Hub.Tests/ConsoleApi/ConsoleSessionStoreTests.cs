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

    private string Login() => _sessions.Create("alice") ?? throw new InvalidOperationException("No session.");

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

    [Fact]
    public void Find_AfterIdleTimeout_ReturnsNull()
    {
        string token = Login();
        _time.Advance(ConsoleSessionStore.IdleTimeout);

        Assert.Null(_sessions.Find(token));
    }

    [Fact]
    public void Find_RequestsExtendTheIdleTimeout()
    {
        string token = Login();
        for (int i = 0; i < 3; i++)
        {
            _time.Advance(ConsoleSessionStore.IdleTimeout - TimeSpan.FromSeconds(1));
            Assert.NotNull(_sessions.Find(token));
        }
    }

    [Fact]
    public void Find_AfterMaxLifetime_ReturnsNullDespiteActivity()
    {
        string token = Login();
        TimeSpan step = ConsoleSessionStore.IdleTimeout - TimeSpan.FromMinutes(1);
        TimeSpan elapsed = TimeSpan.Zero;
        while (elapsed + step < ConsoleSessionStore.MaxLifetime)
        {
            _time.Advance(step);
            elapsed += step;
            Assert.NotNull(_sessions.Find(token));
        }

        _time.Advance(ConsoleSessionStore.MaxLifetime - elapsed);

        Assert.Null(_sessions.Find(token));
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
        string token = Login();
        Assert.True(_store.RemoveUser("alice"));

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
