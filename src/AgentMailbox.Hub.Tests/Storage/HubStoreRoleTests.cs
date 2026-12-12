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
}
