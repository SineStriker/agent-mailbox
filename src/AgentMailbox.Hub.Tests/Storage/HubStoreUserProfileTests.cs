using AgentMailbox.Hub.ConsoleApi;
using AgentMailbox.Hub.Storage;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

/// <summary>
/// Tests the profile and the enabled state of users, see <c>docs/Review.md</c> section 8.1.
/// </summary>
public sealed class HubStoreUserProfileTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-profile-").FullName;

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void NewUser_HasEmptyProfileAndIsEnabled()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));

        StoredUser user = store.FindUser("alice")!;
        Assert.Equal(("", "", "", true), (user.DisplayName, user.Group, user.Note, user.Enabled));
        Assert.Null(store.FindUser("bob"));
    }

    [Fact]
    public void SetProfile_ReplacesAllThreeFields()
    {
        using var store = new HubStore(DatabasePath);
        store.AddUser("alice", "hash");

        Assert.True(store.SetProfile("alice", "爱丽丝", "lab", "line one\nline two"));
        Assert.True(store.SetDisplayName("alice", "Alice"));
        Assert.False(store.SetProfile("bob", "", "", ""));

        StoredUser user = store.ListUserRecords().Single();
        Assert.Equal(("Alice", "lab", "line one\nline two"), (user.DisplayName, user.Group, user.Note));
    }

    [Fact]
    public void Disabled_HidesPasswordHashAndRemovesSessions_UntilEnabled()
    {
        using var store = new HubStore(DatabasePath);
        store.AddUser("alice", "hash-a");
        store.AddUser("bob", "hash-b");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        store.AddSession(new ConsoleSession("key-a", "alice", "hash-a", now, null, now, now, "test"));
        store.AddSession(new ConsoleSession("key-b", "bob", "hash-b", now, null, now, now, "test"));

        Assert.True(store.SetEnabled("alice", false));

        Assert.Null(store.FindPasswordHash("alice"));
        Assert.False(store.FindUser("alice")!.Enabled);
        Assert.Equal("user", store.FindRole("bob"));
        Assert.Null(store.FindSession("key-a"));
        Assert.NotNull(store.FindSession("key-b"));

        Assert.True(store.SetEnabled("alice", true));
        Assert.Equal("hash-a", store.FindPasswordHash("alice"));
        Assert.False(store.SetEnabled("carol", false));
    }

    [Fact]
    public void Open_DatabaseWithoutProfiles_KeepsUsersEnabled()
    {
        using (var store = new HubStore(DatabasePath))
        {
            Assert.True(store.AddUser("alice", "hash"));
        }

        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                ALTER TABLE users DROP COLUMN display_name;
                ALTER TABLE users DROP COLUMN group_name;
                ALTER TABLE users DROP COLUMN note;
                ALTER TABLE users DROP COLUMN enabled;
                """;
            command.ExecuteNonQuery();
        }

        using var reopened = new HubStore(DatabasePath);

        Assert.Equal("hash", reopened.FindPasswordHash("alice"));
        Assert.True(reopened.FindUser("alice")!.Enabled);
        Assert.True(reopened.SetProfile("alice", "A", "", ""));
    }
}
