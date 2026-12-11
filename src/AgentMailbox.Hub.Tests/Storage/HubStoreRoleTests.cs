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

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string[] Roles(HubStore store) => [.. store.ListUserRecords().Select(u => $"{u.Name} {u.Role}")];

    [Fact]
    public void AddUser_FirstUserIsRoot()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.AddUser("bob", "hash"));

        Assert.Equal(UserRole.Root, store.FindRole("alice"));
        Assert.Equal(UserRole.User, store.FindRole("bob"));
        Assert.Null(store.FindRole("carol"));
    }

    [Fact]
    public void Register_FirstUserIsRoot()
    {
        using var store = new HubStore(DatabasePath);
        Assert.Equal(RegistrationOutcome.Root, store.Register("alice", "hash"));
        store.SetRegistrationAllowed(true);
        Assert.Equal(RegistrationOutcome.User, store.Register("bob", "hash"));

        Assert.Equal(["alice root", "bob user"], Roles(store));
    }

    [Fact]
    public void SetRole_ChangesRoleAndRejectsUnknownRole()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.AddUser("bob", "hash"));
        Assert.True(store.AddUser("carol", "hash"));

        Assert.Equal(RoleChange.Changed, store.SetRole("bob", UserRole.Admin));
        Assert.Equal(RoleChange.Changed, store.SetRole("bob", UserRole.User));
        Assert.Equal(RoleChange.Changed, store.SetRole("carol", UserRole.Admin));
        Assert.Equal(RoleChange.NotFound, store.SetRole("dave", UserRole.Admin));
        Assert.Throws<ArgumentException>(() => store.SetRole("bob", "owner"));

        Assert.Equal(["alice root", "bob user", "carol admin"], Roles(store));
    }

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.User)]
    public void SetRole_OfRoot_KeepsRoot(string role)
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));

        Assert.Equal(RoleChange.RootKept, store.SetRole("alice", role));
        Assert.Equal(RoleChange.Changed, store.SetRole("alice", UserRole.Root));
        Assert.Equal(UserRole.Root, store.FindRole("alice"));
    }

    [Fact]
    public void SetRole_Root_TransfersRootAndKeepsOneRoot()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.AddUser("bob", "hash"));

        Assert.Equal(RoleChange.Changed, store.SetRole("bob", UserRole.Root));

        Assert.Equal(["alice admin", "bob root"], Roles(store));
    }

    [Fact]
    public void RemoveUser_KeepsRoot()
    {
        using var store = new HubStore(DatabasePath);
        Assert.True(store.AddUser("alice", "hash"));
        Assert.True(store.AddUser("bob", "hash"));

        Assert.False(store.RemoveUser("alice"));
        Assert.True(store.RemoveUser("bob"));
        Assert.Equal(["alice root"], Roles(store));
    }

    [Fact]
    public void Open_DatabaseWithoutRoles_MakesEarliestUserRoot()
    {
        using (var store = new HubStore(DatabasePath))
        {
            Assert.True(store.AddUser("alice", "hash"));
            Assert.True(store.AddUser("bob", "hash"));
        }

        Sql("""
            ALTER TABLE users DROP COLUMN role;
            UPDATE users SET created_at = '2026-01-01T00:00:00.0000000+00:00' WHERE name = 'bob';
            """);

        using var reopened = new HubStore(DatabasePath);

        Assert.Equal(["alice user", "bob root"], Roles(reopened));
    }

    [Fact]
    public void Open_DatabaseWithoutRoot_MakesEarliestAdministratorRoot()
    {
        using (var store = new HubStore(DatabasePath))
        {
            Assert.True(store.AddUser("alice", "hash"));
            Assert.True(store.AddUser("bob", "hash"));
            Assert.True(store.AddUser("carol", "hash"));
        }

        // A database of the two-role version: alice is the earliest user but not an administrator.
        Sql("""
            UPDATE users SET role = 'user' WHERE name = 'alice';
            UPDATE users SET role = 'admin' WHERE name IN ('bob', 'carol');
            UPDATE users SET created_at = '2026-01-01T00:00:00.0000000+00:00' WHERE name = 'alice';
            UPDATE users SET created_at = '2026-02-01T00:00:00.0000000+00:00' WHERE name = 'carol';
            UPDATE users SET created_at = '2026-03-01T00:00:00.0000000+00:00' WHERE name = 'bob';
            """);

        using (var reopened = new HubStore(DatabasePath))
        {
            Assert.Equal(["alice user", "bob admin", "carol root"], Roles(reopened));
        }

        // Opening again changes nothing, because a root exists.
        using var again = new HubStore(DatabasePath);
        Assert.Equal(["alice user", "bob admin", "carol root"], Roles(again));
    }
}
