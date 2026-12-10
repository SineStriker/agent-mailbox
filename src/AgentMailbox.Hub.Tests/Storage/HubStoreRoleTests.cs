using AgentMailbox.Hub.Storage;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

/// <summary>
/// Tests the roles of hub users, see <c>docs/Review.md</c> section 8.1.
/// </summary>
public sealed class HubStoreRoleTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-roles-").FullName;

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void AddUser_FirstUserIsAdministrator()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.AddUser("bob", "hash"));

        Assert.Equal(UserRole.Admin, store.FindRole("alice"));
        Assert.Equal(UserRole.User, store.FindRole("bob"));
        Assert.Null(store.FindRole("carol"));
    }

    [Fact]
    public void AddUser_AfterAllUsersRemoved_FirstUserIsAdministratorAgain()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.RemoveUser("alice"));

        Assert.True(store.AddUser("bob", "hash"));

        Assert.Equal(UserRole.Admin, store.FindRole("bob"));
    }

    [Fact]
    public void SetRole_ChangesRoleAndRejectsUnknownRole()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.AddUser("bob", "hash"));

        Assert.True(store.SetRole("bob", UserRole.Admin));
        Assert.True(store.SetRole("alice", UserRole.User));
        Assert.False(store.SetRole("carol", UserRole.Admin));
        Assert.Throws<ArgumentException>(() => store.SetRole("bob", "root"));

        Assert.Equal(["alice user", "bob admin"], store.ListUserRecords().Select(u => $"{u.Name} {u.Role}"));
    }

    [Fact]
    public void Open_DatabaseWithoutRoles_MakesEarliestUserAdministrator()
    {
        using (var store = new HubStore(DatabasePath))
        {
            Assert.True(store.AddUser("alice", "hash"));
            Assert.True(store.AddUser("bob", "hash"));
        }

        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = """
                ALTER TABLE users DROP COLUMN role;
                UPDATE users SET created_at = '2026-01-01T00:00:00.0000000+00:00' WHERE name = 'bob';
                """;
            command.ExecuteNonQuery();
        }

        using var reopened = new HubStore(DatabasePath);

        Assert.Equal(UserRole.Admin, reopened.FindRole("bob"));
        Assert.Equal(UserRole.User, reopened.FindRole("alice"));
    }
}
