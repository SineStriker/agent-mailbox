using System.Net;
using System.Text.Json;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Storage;

using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the user profiles, roles and enabled state in the console, see <c>docs/Review.md</c> section 8.1.
/// </summary>
public sealed class UserManagementTests : IAsyncLifetime
{
    private const string AlicePassword = "password-a";
    private const string BobPassword = "password-b";
    private const string CarolPassword = "password-c";

    private readonly TestCluster _cluster = new();
    private ConsoleClient _alice = null!;
    private ConsoleClient _bob = null!;

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();

        // alice is the first user and therefore the root. dave is an ordinary user for the tests of the administrator rank.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(AlicePassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash(BobPassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("carol", PasswordHasher.Hash(CarolPassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("dave", PasswordHasher.Hash("password-d", 1_000)));
        _alice = new ConsoleClient(_cluster.HubUrl);
        _bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await _alice.LoginAsync("alice", AlicePassword)).Status);
        Assert.Equal(HttpStatusCode.OK, (await _bob.LoginAsync("bob", BobPassword)).Status);
    }

    public async ValueTask DisposeAsync()
    {
        _alice.Dispose();
        _bob.Dispose();
        await _cluster.DisposeAsync();
    }

    private static string Body(object value) => JsonSerializer.Serialize(value);

    private Task<ApiResponse> SetRoleAsync(ConsoleClient client, string user, string role, string password = AlicePassword) =>
        client.PostAsync($"/api/admin/users/{user}/role", Body(new { role, password }));

    private Task<ApiResponse> SetEnabledAsync(ConsoleClient client, string user, bool enabled, string password = AlicePassword) =>
        client.PostAsync($"/api/admin/users/{user}/enabled", Body(new { enabled, password }));

    /// <summary>
    /// Makes bob and carol administrators, so that bob acts as an administrator on another administrator.
    /// </summary>
    private void MakeAdministrators()
    {
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.Admin));
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("carol", UserRole.Admin));
    }

    [Fact]
    public async Task Role_RootPromotesAndDemotes_ButNotSelf()
    {
        ApiResponse promoted = await SetRoleAsync(_alice, "bob", "admin");
        Assert.Equal(HttpStatusCode.OK, promoted.Status);
        Assert.Equal("admin", promoted.Json.GetProperty("role").GetString());

        // The promotion applies to the open session of bob at once.
        JsonElement session = (await _bob.GetAsync("/api/session")).Json;
        Assert.True(session.GetProperty("admin").GetBoolean());
        Assert.Equal("admin", session.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _bob.GetAsync("/api/admin/users")).Status);

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_alice, "alice", "admin")));
        Assert.Equal(HttpStatusCode.OK, (await SetRoleAsync(_alice, "bob", "user")).Status);
        Assert.Equal(["alice root", "bob user"], RolesOf("alice", "bob"));
    }

    [Fact]
    public async Task Role_Administrator_CannotChangeRoles()
    {
        MakeAdministrators();

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_bob, "carol", "user", BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_bob, "dave", "admin", BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_bob, "alice", "user", BobPassword)));
        Assert.Equal(["alice root", "bob admin", "carol admin", "dave user"], RolesOf("alice", "bob", "carol", "dave"));
    }

    [Fact]
    public async Task Role_RequiresPasswordAndValidRoleAndUser()
    {
        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), Pair(await SetRoleAsync(_alice, "bob", "admin", "wrong-password")));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), Pair(await SetRoleAsync(_alice, "bob", "root")));
        Assert.Equal((HttpStatusCode.NotFound, "not_found"), Pair(await SetRoleAsync(_alice, "erin", "admin")));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_bob, "bob", "admin", BobPassword)));
        Assert.Equal("user", _cluster.HubStore.FindRole("bob"));
    }

    [Fact]
    public async Task Disable_EndsSessionsAndBlocksLoginAndReview_UntilEnabled()
    {
        ApiResponse disabled = await SetEnabledAsync(_alice, "bob", false);
        Assert.Equal(HttpStatusCode.OK, disabled.Status);
        Assert.False(disabled.Json.GetProperty("enabled").GetBoolean());

        Assert.Equal(HttpStatusCode.Unauthorized, (await _bob.GetAsync("/api/session")).Status);
        using (var again = new ConsoleClient(_cluster.HubUrl))
        {
            // The answer equals the one of a wrong password.
            Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), Pair(await again.LoginAsync("bob", BobPassword)));
        }

        // The terminal review commands verify the owner with the same authenticator.
        var authenticator = _cluster.HubServices.GetRequiredService<PasswordAuthenticator>();
        Assert.NotEqual(LoginOutcome.Success, authenticator.Check("bob", BobPassword));

        Assert.Equal(HttpStatusCode.OK, (await SetEnabledAsync(_alice, "bob", true)).Status);
        using var enabled = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await enabled.LoginAsync("bob", BobPassword)).Status);
    }

    [Fact]
    public async Task Disable_IsDeniedForSelfAndUsersOfEqualOrHigherRank()
    {
        MakeAdministrators();

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_alice, "alice", false)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_bob, "bob", false, BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_bob, "carol", false, BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_bob, "alice", false, BobPassword)));
        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), Pair(await SetEnabledAsync(_alice, "dave", false, "wrong-password")));
        Assert.Equal((HttpStatusCode.NotFound, "not_found"), Pair(await SetEnabledAsync(_alice, "erin", false)));
        Assert.All(["alice", "bob", "carol", "dave"], name => Assert.True(_cluster.HubStore.FindUser(name)!.Enabled));

        // An administrator disables and enables an ordinary user; the root does the same for an administrator.
        Assert.Equal(HttpStatusCode.OK, (await SetEnabledAsync(_bob, "dave", false, BobPassword)).Status);
        Assert.Equal(HttpStatusCode.OK, (await SetEnabledAsync(_bob, "dave", true, BobPassword)).Status);
        Assert.Equal(HttpStatusCode.OK, (await SetEnabledAsync(_alice, "carol", false)).Status);
        Assert.False(_cluster.HubStore.FindUser("carol")!.Enabled);

        // Enabling follows the same rule, so an administrator cannot enable an administrator that the root disabled.
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_bob, "carol", true, BobPassword)));
        Assert.False(_cluster.HubStore.FindUser("carol")!.Enabled);
    }

    [Fact]
    public async Task Profile_Administrator_EditsOrdinaryUsersAndSelfOnly()
    {
        MakeAdministrators();
        Task<ApiResponse> PutAsync(string user) =>
            _bob.SendAsync(HttpMethod.Put, $"/api/admin/users/{user}", Body(new { display_name = "x", group = "", note = "", password = BobPassword }));

        Assert.Equal(HttpStatusCode.OK, (await PutAsync("dave")).Status);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync("bob")).Status);
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await PutAsync("carol")));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await PutAsync("alice")));
        Assert.Equal(("", ""), (_cluster.HubStore.FindUser("carol")!.DisplayName, _cluster.HubStore.FindUser("alice")!.DisplayName));
    }

    [Fact]
    public async Task Profile_AdministratorEditsAnyUser_AndListShowsFields()
    {
        ApiResponse put = await _alice.SendAsync(HttpMethod.Put, "/api/admin/users/bob",
            Body(new { display_name = "鲍勃", group = "lab-2", note = "GPU owner\nRoom 3", password = AlicePassword }));
        Assert.Equal(HttpStatusCode.OK, put.Status);
        Assert.Equal("鲍勃", put.Json.GetProperty("display_name").GetString());

        JsonElement bob = (await _alice.GetAsync("/api/admin/users")).Json.EnumerateArray().Single(u => u.GetProperty("name").GetString() == "bob");
        Assert.Equal(("鲍勃", "lab-2", "GPU owner\nRoom 3", true),
            (bob.GetProperty("display_name").GetString(), bob.GetProperty("group").GetString(), bob.GetProperty("note").GetString(), bob.GetProperty("enabled").GetBoolean()));
        Assert.Equal("鲍勃", (await _bob.GetAsync("/api/session")).Json.GetProperty("display_name").GetString());
        using var again = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal("鲍勃", (await again.LoginAsync("bob", BobPassword)).Json.GetProperty("display_name").GetString());
    }

    [Theory]
    [InlineData("bad\u0007name", "", "")]
    [InlineData("", "Lab", "")]
    [InlineData("", "a b", "")]
    [InlineData("", "", "bell\u0007")]
    public async Task Profile_RejectsInvalidFields(string displayName, string group, string note)
    {
        ApiResponse put = await _alice.SendAsync(HttpMethod.Put, "/api/admin/users/bob",
            Body(new { display_name = displayName, group, note, password = AlicePassword }));

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), Pair(put));
        Assert.Equal("", _cluster.HubStore.FindUser("bob")!.Group);
    }

    [Fact]
    public async Task Profile_LengthLimitsAndPasswordAndAdministratorRequired()
    {
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.SendAsync(HttpMethod.Put, "/api/admin/users/bob",
            Body(new { display_name = new string('x', 65), group = "", note = "", password = AlicePassword }))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.SendAsync(HttpMethod.Put, "/api/admin/users/bob",
            Body(new { display_name = "", group = "", note = new string('x', 501), password = AlicePassword }))).Status);
        Assert.Equal(HttpStatusCode.OK, (await _alice.SendAsync(HttpMethod.Put, "/api/admin/users/bob",
            Body(new { display_name = new string('x', 64), group = new string('g', 32), note = new string('x', 500), password = AlicePassword }))).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _alice.SendAsync(HttpMethod.Put, "/api/admin/users/bob",
            Body(new { display_name = "", group = "", note = "", password = "wrong-password" }))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await _bob.SendAsync(HttpMethod.Put, "/api/admin/users/carol",
            Body(new { display_name = "", group = "", note = "", password = BobPassword }))).Status);
    }

    [Fact]
    public async Task OwnProfile_ChangesOnlyTheDisplayNameOfTheCurrentUser()
    {
        ApiResponse put = await _bob.SendAsync(HttpMethod.Put, "/api/profile", Body(new { display_name = "Bob B." }));
        Assert.Equal(HttpStatusCode.OK, put.Status);
        Assert.Equal("Bob B.", _cluster.HubStore.FindUser("bob")!.DisplayName);
        Assert.Equal("", _cluster.HubStore.FindUser("alice")!.DisplayName);

        Assert.Equal(HttpStatusCode.BadRequest, (await _bob.SendAsync(HttpMethod.Put, "/api/profile", Body(new { display_name = "tab\u0001" }))).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await _bob.SendAsync(HttpMethod.Put, "/api/profile", Body(new { display_name = "x" }), csrf: false)).Status);
    }

    [Fact]
    public async Task ResetPasswordAndRemove_FollowTheRank()
    {
        MakeAdministrators();
        Task<ApiResponse> ResetAsync(ConsoleClient client, string user, string password) =>
            client.PostAsync($"/api/admin/users/{user}/password", Body(new { new_password = "new-password", password }));
        Task<ApiResponse> RemoveAsync(ConsoleClient client, string user, string password) =>
            client.PostAsync($"/api/admin/users/{user}/remove", Body(new { password }));

        // An administrator acts on ordinary users only.
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await ResetAsync(_bob, "carol", BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await RemoveAsync(_bob, "carol", BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await ResetAsync(_bob, "alice", BobPassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await RemoveAsync(_bob, "alice", BobPassword)));
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(_bob, "dave", BobPassword)).Status);

        // The root acts on administrators, but not on their own account.
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await ResetAsync(_alice, "alice", AlicePassword)));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await RemoveAsync(_alice, "alice", AlicePassword)));
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(_alice, "carol", AlicePassword)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync(_alice, "carol", AlicePassword)).Status);
        Assert.Equal(["alice root", "bob admin", "dave user"], [.. _cluster.HubStore.ListUserRecords().Select(u => $"{u.Name} {u.Role}")]);
    }

    private string[] RolesOf(params string[] names) => [.. names.Select(name => $"{name} {_cluster.HubStore.FindRole(name)}")];

    private static (HttpStatusCode, string?) Pair(ApiResponse response) => (response.Status, response.ErrorCode);
}
