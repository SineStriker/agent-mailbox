using System.Net;
using System.Text.Json;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;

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

        // alice is the first user and therefore the administrator.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(AlicePassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash(BobPassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("carol", PasswordHasher.Hash(CarolPassword, 1_000)));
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

    [Fact]
    public async Task Role_AdministratorPromotesAndDemotesOthers_ButNotSelf()
    {
        ApiResponse promoted = await SetRoleAsync(_alice, "bob", "admin");
        Assert.Equal(HttpStatusCode.OK, promoted.Status);
        Assert.Equal("admin", promoted.Json.GetProperty("role").GetString());

        // The promotion applies to the open session of bob at once.
        Assert.True((await _bob.GetAsync("/api/session")).Json.GetProperty("admin").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await _bob.GetAsync("/api/admin/users")).Status);

        // bob, now an administrator, demotes alice; neither may change their own role.
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_bob, "bob", "user", BobPassword)));
        Assert.Equal(HttpStatusCode.OK, (await SetRoleAsync(_bob, "alice", "user", BobPassword)).Status);
        Assert.Equal("user", _cluster.HubStore.FindRole("alice"));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetRoleAsync(_alice, "carol", "admin")));
    }

    [Fact]
    public async Task Role_RequiresPasswordAndValidRoleAndUser()
    {
        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), Pair(await SetRoleAsync(_alice, "bob", "admin", "wrong-password")));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), Pair(await SetRoleAsync(_alice, "bob", "root")));
        Assert.Equal((HttpStatusCode.NotFound, "not_found"), Pair(await SetRoleAsync(_alice, "dave", "admin")));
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
    public async Task Disable_IsDeniedForSelfAndOtherAdministrators()
    {
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_alice, "alice", false)));
        Assert.Equal(HttpStatusCode.OK, (await SetRoleAsync(_alice, "carol", "admin")).Status);
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await SetEnabledAsync(_alice, "carol", false)));
        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), Pair(await SetEnabledAsync(_alice, "bob", false, "wrong-password")));
        Assert.Equal((HttpStatusCode.NotFound, "not_found"), Pair(await SetEnabledAsync(_alice, "dave", false)));
        Assert.True(_cluster.HubStore.FindUser("carol")!.Enabled);
        Assert.True(_cluster.HubStore.FindUser("bob")!.Enabled);

        // After the demotion, the former administrator can be disabled.
        Assert.Equal(HttpStatusCode.OK, (await SetRoleAsync(_alice, "carol", "user")).Status);
        Assert.Equal(HttpStatusCode.OK, (await SetEnabledAsync(_alice, "carol", false)).Status);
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
    public async Task ResetPasswordAndRemove_StillDenyAdministrators()
    {
        Assert.Equal(HttpStatusCode.OK, (await SetRoleAsync(_alice, "carol", "admin")).Status);
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(await _alice.PostAsync("/api/admin/users/carol/remove", Body(new { password = AlicePassword }))));
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"),
            Pair(await _alice.PostAsync("/api/admin/users/carol/password", Body(new { new_password = "new-password-c", password = AlicePassword }))));
    }

    private static (HttpStatusCode, string?) Pair(ApiResponse response) => (response.Status, response.ErrorCode);
}
