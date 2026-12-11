using System.Net;
using System.Text.Json;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Storage;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests registration in the console and the setting that allows it, see <c>docs/Review.md</c> section 8.1.
/// </summary>
public sealed class RegistrationTests : IAsyncLifetime
{
    private const string Password = "password-1";

    private readonly TestCluster _cluster = new();
    private readonly List<ConsoleClient> _clients = [];

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (ConsoleClient client in _clients)
        {
            client.Dispose();
        }

        await _cluster.DisposeAsync();
    }

    private ConsoleClient Client()
    {
        var client = new ConsoleClient(_cluster.HubUrl);
        _clients.Add(client);
        return client;
    }

    private static string Body(string name, string password = Password) =>
        JsonSerializer.Serialize(new Dictionary<string, string> { ["name"] = name, ["password"] = password });

    private static Task<ApiResponse> RegisterAsync(ConsoleClient client, string name, string password = Password) =>
        client.SendAsync(HttpMethod.Post, "/api/register", Body(name, password));

    private async Task<ConsoleClient> RegisterAdminAsync()
    {
        ConsoleClient admin = Client();
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(admin, "alice")).Status);
        Assert.Equal(HttpStatusCode.OK, (await admin.LoginAsync("alice", Password)).Status);
        return admin;
    }

    private static Task<ApiResponse> SetRegistrationAsync(ConsoleClient client, bool allowed, string password = Password) =>
        client.SendAsync(HttpMethod.Put, "/api/admin/settings", $$"""{"registration":{{(allowed ? "true" : "false")}},"password":"{{password}}"}""");

    [Fact]
    public async Task Status_WithoutUsers_IsOpenForFirstUser()
    {
        ApiResponse status = await Client().GetAsync("/api/register");

        Assert.Equal(HttpStatusCode.OK, status.Status);
        Assert.True(status.Json.GetProperty("open").GetBoolean());
        Assert.True(status.Json.GetProperty("first").GetBoolean());
    }

    [Fact]
    public async Task FirstRegistration_CreatesAdministratorWhoCanLogIn()
    {
        ConsoleClient client = Client();

        ApiResponse response = await RegisterAsync(client, "alice");

        Assert.Equal(HttpStatusCode.Created, response.Status);
        Assert.True(response.Json.GetProperty("admin").GetBoolean());
        Assert.Equal(UserRole.Admin, _cluster.HubStore.FindRole("alice"));
        // Registration does not create a session.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).Status);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync("alice", Password)).Status);
        Assert.True((await client.GetAsync("/api/session")).Json.GetProperty("admin").GetBoolean());
    }

    [Fact]
    public async Task Registration_AfterFirstUser_IsDeniedByDefault()
    {
        await RegisterAdminAsync();

        ApiResponse status = await Client().GetAsync("/api/register");
        ApiResponse response = await RegisterAsync(Client(), "mallory");

        Assert.False(status.Json.GetProperty("open").GetBoolean());
        Assert.False(status.Json.GetProperty("first").GetBoolean());
        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), (response.Status, response.ErrorCode));
        Assert.Null(_cluster.HubStore.FindRole("mallory"));
    }

    [Fact]
    public async Task Registration_AfterUserAddedOnHub_IsDeniedByDefault()
    {
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(Password, 1_000)));

        ApiResponse response = await RegisterAsync(Client(), "mallory");

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), (response.Status, response.ErrorCode));
        Assert.Null(_cluster.HubStore.FindRole("mallory"));
    }

    [Fact]
    public async Task Registration_WhenAllowed_CreatesOrdinaryUserWithoutMachines()
    {
        ConsoleClient admin = await RegisterAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, true)).Status);
        ConsoleClient bob = Client();

        ApiResponse response = await RegisterAsync(bob, "bob");

        Assert.Equal(HttpStatusCode.Created, response.Status);
        Assert.False(response.Json.GetProperty("admin").GetBoolean());
        Assert.Equal(UserRole.User, _cluster.HubStore.FindRole("bob"));
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", Password)).Status);
        Assert.Equal(0, (await bob.GetAsync("/api/machines")).Json.GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/users")).Status);
    }

    [Fact]
    public async Task Registration_DisallowedAgain_IsDenied()
    {
        ConsoleClient admin = await RegisterAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, true)).Status);
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, false)).Status);

        ApiResponse response = await RegisterAsync(Client(), "bob");

        Assert.Equal(HttpStatusCode.Forbidden, response.Status);
        Assert.False((await admin.GetAsync("/api/admin/settings")).Json.GetProperty("registration").GetBoolean());
    }

    [Fact]
    public async Task ConcurrentFirstRegistrations_CreateOneAdministrator()
    {
        ApiResponse[] responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => RegisterAsync(Client(), $"user{i}")));

        Assert.Single(responses, response => response.Status == HttpStatusCode.Created);
        Assert.All(responses.Where(response => response.Status != HttpStatusCode.Created), response => Assert.Equal(HttpStatusCode.Forbidden, response.Status));
        IReadOnlyList<StoredUser> users = _cluster.HubStore.ListUserRecords();
        Assert.Equal(UserRole.Admin, Assert.Single(users).Role);
    }

    [Fact]
    public async Task Registration_WithRoleField_IsRejected()
    {
        ConsoleClient admin = await RegisterAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, true)).Status);

        ApiResponse response = await Client().SendAsync(HttpMethod.Post, "/api/register", $$"""{"name":"bob","password":"{{Password}}","role":"admin"}""");

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (response.Status, response.ErrorCode));
        Assert.Null(_cluster.HubStore.FindRole("bob"));
    }

    [Theory]
    [InlineData("Bob", Password)]
    [InlineData("bob/../x", Password)]
    [InlineData("bob", "short")]
    public async Task Registration_InvalidNameOrPassword_IsRejected(string name, string password)
    {
        ApiResponse response = await RegisterAsync(Client(), name, password);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (response.Status, response.ErrorCode));
        Assert.Empty(_cluster.HubStore.ListUsers());
    }

    [Fact]
    public async Task Registration_ExistingName_IsConflict()
    {
        ConsoleClient admin = await RegisterAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, true)).Status);

        ApiResponse response = await RegisterAsync(Client(), "alice", "other-password");

        Assert.Equal((HttpStatusCode.Conflict, "already_exists"), (response.Status, response.ErrorCode));
        Assert.Equal(HttpStatusCode.OK, (await Client().LoginAsync("alice", Password)).Status);
    }

    [Fact]
    public async Task Registration_WithoutCsrfHeader_IsRejected()
    {
        ApiResponse response = await Client().SendAsync(HttpMethod.Post, "/api/register", Body("alice"), csrf: false);

        Assert.Equal((HttpStatusCode.Forbidden, "csrf"), (response.Status, response.ErrorCode));
        Assert.Empty(_cluster.HubStore.ListUsers());
    }

    [Fact]
    public async Task Registration_BeyondLimit_IsRateLimited()
    {
        ConsoleClient admin = await RegisterAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, true)).Status);

        // The first registration of alice counted as well.
        for (int i = 1; i < Hub.ConsoleApi.RegistrationLimiter.Limit; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(Client(), $"user{i}")).Status);
        }

        ApiResponse response = await RegisterAsync(Client(), "late");

        Assert.Equal((HttpStatusCode.TooManyRequests, "rate_limited"), (response.Status, response.ErrorCode));
        Assert.Null(_cluster.HubStore.FindRole("late"));
    }

    [Fact]
    public async Task Settings_NonAdministrator_IsDenied()
    {
        ConsoleClient admin = await RegisterAdminAsync();
        Assert.Equal(HttpStatusCode.OK, (await SetRegistrationAsync(admin, true)).Status);
        ConsoleClient bob = Client();
        Assert.Equal(HttpStatusCode.Created, (await RegisterAsync(bob, "bob")).Status);
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", Password)).Status);

        ApiResponse put = await SetRegistrationAsync(bob, false);

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), (put.Status, put.ErrorCode));
        Assert.Equal(HttpStatusCode.Forbidden, (await bob.GetAsync("/api/admin/settings")).Status);
        Assert.True(_cluster.HubStore.RegistrationAllowed());
    }

    [Fact]
    public async Task Settings_WrongPassword_IsRejectedAndUnchanged()
    {
        ConsoleClient admin = await RegisterAdminAsync();

        ApiResponse put = await SetRegistrationAsync(admin, true, "wrong-password");

        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), (put.Status, put.ErrorCode));
        Assert.False(_cluster.HubStore.RegistrationAllowed());
    }

    [Fact]
    public async Task Settings_WithoutSession_IsUnauthorized()
    {
        await RegisterAdminAsync();

        ApiResponse put = await SetRegistrationAsync(Client(), true);

        Assert.Equal(HttpStatusCode.Unauthorized, put.Status);
        Assert.False(_cluster.HubStore.RegistrationAllowed());
    }
}
