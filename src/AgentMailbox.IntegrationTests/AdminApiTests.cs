using System.Net;
using System.Text.Json;

using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;

using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the message, password and administration API of the console, see <c>docs/Review.md</c> section 8.1.
/// </summary>
public sealed class AdminApiTests : IAsyncLifetime
{
    private const string AlicePassword = "password-a";
    private const string BobPassword = "password-b";

    private readonly TestCluster _cluster = new();
    private readonly string _shared = Directory.CreateTempSubdirectory("amb-admin-").FullName;
    private ConsoleClient _alice = null!;
    private ConsoleClient _bob = null!;

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        _cluster.RegisterMachine("lab3");

        // alice is the first user and therefore the root. bob owns gpu2.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(AlicePassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash(BobPassword, 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "bob"));
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2", [new RootOptions("work", _shared, ["*"], [], [])]);
        _cluster.StartDaemon("lab3");

        _alice = new ConsoleClient(_cluster.HubUrl);
        _bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await _alice.LoginAsync("alice", AlicePassword)).Status);
        Assert.Equal(HttpStatusCode.OK, (await _bob.LoginAsync("bob", BobPassword)).Status);
        await WaitConnectedAsync("ws1");
        await WaitConnectedAsync("gpu2");
        await WaitConnectedAsync("lab3");
    }

    public async ValueTask DisposeAsync()
    {
        _alice.Dispose();
        _bob.Dispose();
        await _cluster.DisposeAsync();
        Directory.Delete(_shared, recursive: true);
    }

    private ConnectionRegistry Registry => _cluster.HubServices.GetRequiredService<ConnectionRegistry>();

    [Fact]
    public async Task Session_ReportsAdministrator()
    {
        Assert.True((await _alice.GetAsync("/api/session")).Json.GetProperty("admin").GetBoolean());
        Assert.False((await _bob.GetAsync("/api/session")).Json.GetProperty("admin").GetBoolean());
    }

    [Theory]
    [InlineData("GET", "/api/admin/users")]
    [InlineData("GET", "/api/admin/machines")]
    [InlineData("GET", "/api/admin/audit")]
    [InlineData("POST", "/api/admin/users")]
    [InlineData("POST", "/api/admin/machines/ws1/remove")]
    public async Task AdminApi_NonAdministrator_IsDenied(string method, string path)
    {
        ApiResponse response = await _bob.SendAsync(new HttpMethod(method), path, $$"""{"password":"{{BobPassword}}"}""");

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), (response.Status, response.ErrorCode));
        Assert.NotNull(_cluster.HubStore.FindRole("bob"));
        Assert.Contains("ws1", _cluster.HubStore.ListMachines());
    }

    [Fact]
    public async Task RoleChangedOnHub_AppliesToExistingSession()
    {
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.Admin));
        Assert.Equal(HttpStatusCode.OK, (await _bob.GetAsync("/api/admin/users")).Status);

        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.User));
        Assert.Equal(HttpStatusCode.Forbidden, (await _bob.GetAsync("/api/admin/users")).Status);
    }

    [Fact]
    public async Task RootTransferredOnHub_AppliesToExistingSessions()
    {
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.Root));

        Assert.Equal("root", (await _bob.GetAsync("/api/session")).Json.GetProperty("role").GetString());
        Assert.Equal("admin", (await _alice.GetAsync("/api/session")).Json.GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, (await _bob.GetAsync("/api/admin/data")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await _alice.GetAsync("/api/admin/data")).Status);
    }

    [Theory]
    [InlineData("POST", "/api/admin/users/alice/role")]
    [InlineData("PUT", "/api/admin/settings")]
    [InlineData("POST", "/api/admin/machines")]
    [InlineData("POST", "/api/admin/machines/lab3/token")]
    [InlineData("POST", "/api/admin/machines/lab3/remove")]
    [InlineData("GET", "/api/admin/data")]
    [InlineData("GET", "/api/admin/data/cleanup?before=2026-01-01T00:00:00Z")]
    [InlineData("POST", "/api/admin/data/cleanup")]
    [InlineData("PUT", "/api/admin/data/retention")]
    [InlineData("POST", "/api/admin/data/vacuum")]
    public async Task RootOnlyApi_Administrator_IsDenied(string method, string path)
    {
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.Admin));

        ApiResponse response = await _bob.SendAsync(new HttpMethod(method), path,
            $$"""{"role":"user","registration":true,"id":"new5","before":"2026-01-01T00:00:00Z","messages":true,"audit":true,"message_retention_days":30,"audit_retention_days":30,"password":"{{BobPassword}}"}""");

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), (response.Status, response.ErrorCode));
        Assert.Equal(UserRole.Root, _cluster.HubStore.FindRole("alice"));
        Assert.False(_cluster.HubStore.RegistrationAllowed());
        Assert.Equal(["gpu2", "lab3", "ws1"], _cluster.HubStore.ListMachines().Order());
        Assert.NotNull(Registry.Find("lab3"));
        Assert.Null(_cluster.HubStore.Summarize().MessageRetentionDays);
    }

    [Theory]
    [InlineData("/api/admin/users")]
    [InlineData("/api/admin/machines")]
    [InlineData("/api/admin/audit")]
    [InlineData("/api/admin/settings")]
    public async Task AdministratorApi_Administrator_IsAllowed(string path)
    {
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.Admin));

        Assert.Equal(HttpStatusCode.OK, (await _bob.GetAsync(path)).Status);
    }

    [Fact]
    public async Task Owners_AreSetByAdministrator()
    {
        Assert.Equal(RoleChange.Changed, _cluster.HubStore.SetRole("bob", UserRole.Admin));

        Assert.Equal(HttpStatusCode.NoContent,
            (await _bob.PostAsync("/api/admin/machines/lab3/owners", $$"""{"user":"bob","password":"{{BobPassword}}"}""")).Status);
        Assert.Contains("lab3", _cluster.HubStore.OwnedMachines("bob"));
    }

    [Fact]
    public async Task AddUser_RequiresPasswordOfAdministrator()
    {
        ApiResponse wrong = await _alice.PostAsync("/api/admin/users", """{"name":"carol","new_password":"password-c","password":"wrong-password"}""");
        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), (wrong.Status, wrong.ErrorCode));
        Assert.Null(_cluster.HubStore.FindRole("carol"));

        ApiResponse added = await _alice.PostAsync("/api/admin/users", $$"""{"name":"carol","new_password":"password-c","password":"{{AlicePassword}}"}""");
        Assert.Equal(HttpStatusCode.Created, added.Status);
        Assert.Equal(UserRole.User, _cluster.HubStore.FindRole("carol"));
        using var carol = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await carol.LoginAsync("carol", "password-c")).Status);

        ApiResponse again = await _alice.PostAsync("/api/admin/users", $$"""{"name":"carol","new_password":"password-c","password":"{{AlicePassword}}"}""");
        Assert.Equal(HttpStatusCode.Conflict, again.Status);
    }

    [Theory]
    [InlineData("""{"name":"Carol","new_password":"password-c"}""")]
    [InlineData("""{"name":"carol","new_password":"short"}""")]
    public async Task AddUser_InvalidNameOrPassword_IsRejected(string fields)
    {
        string body = fields.TrimEnd('}') + $$""","password":"{{AlicePassword}}"}""";
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.PostAsync("/api/admin/users", body)).Status);
    }

    [Fact]
    public async Task ResetPasswordAndRemove_EndSessionsOfUser()
    {
        ApiResponse reset = await _alice.PostAsync("/api/admin/users/bob/password", $$"""{"new_password":"password-new","password":"{{AlicePassword}}"}""");
        Assert.Equal(HttpStatusCode.NoContent, reset.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _bob.GetAsync("/api/session")).Status);
        Assert.Equal(HttpStatusCode.OK, (await _bob.LoginAsync("bob", "password-new")).Status);

        ApiResponse removed = await _alice.PostAsync("/api/admin/users/bob/remove", $$"""{"password":"{{AlicePassword}}"}""");
        Assert.Equal(HttpStatusCode.NoContent, removed.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _bob.GetAsync("/api/session")).Status);
        Assert.Null(_cluster.HubStore.FindRole("bob"));
    }

    [Fact]
    public async Task ResetPasswordAndRemove_OfRoot_AreDenied()
    {
        ApiResponse reset = await _alice.PostAsync("/api/admin/users/alice/password", $$"""{"new_password":"password-new","password":"{{AlicePassword}}"}""");
        ApiResponse removed = await _alice.PostAsync("/api/admin/users/alice/remove", $$"""{"password":"{{AlicePassword}}"}""");

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (reset.Status, removed.Status));
        Assert.Equal(UserRole.Root, _cluster.HubStore.FindRole("alice"));
        Assert.Equal(HttpStatusCode.OK, (await _alice.LoginAsync("alice", AlicePassword)).Status);
    }

    [Fact]
    public async Task ListUsersAndMachines_ShowRolesOwnersAndState()
    {
        JsonElement users = (await _alice.GetAsync("/api/admin/users")).Json;
        Assert.Equal(["alice root", "bob user"], users.EnumerateArray().Select(u => $"{u.GetProperty("name").GetString()} {u.GetProperty("role").GetString()}"));
        Assert.Equal("gpu2", users[1].GetProperty("machines")[0].GetString());

        JsonElement machines = (await _alice.GetAsync("/api/admin/machines")).Json;
        JsonElement gpu2 = machines.EnumerateArray().Single(m => m.GetProperty("id").GetString() == "gpu2");
        Assert.True(gpu2.GetProperty("online").GetBoolean());
        Assert.Equal("bob", gpu2.GetProperty("owners")[0].GetString());
    }

    [Fact]
    public async Task AddMachine_ReturnsTokenThatConnects()
    {
        ApiResponse added = await _alice.PostAsync("/api/admin/machines", $$"""{"id":"new4","password":"{{AlicePassword}}"}""");

        Assert.Equal(HttpStatusCode.Created, added.Status);
        _cluster.WriteToken("new4", added.Json.GetProperty("token").GetString()!);
        _cluster.StartDaemon("new4");
        await WaitConnectedAsync("new4");
    }

    // The forced command of authorized_keys cannot contain the backslashes of a Windows path.
    [UnixFact]
    public async Task AddMachine_WithSshKey_ReturnsAuthorizedKeyAndNoToken()
    {
        const string Key = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIGnTqTdbRzJ0x8u1lK0vN4m7uR3bH0h6b8iQ2yX2F9cP dev@new4";
        ApiResponse added = await _alice.PostAsync("/api/admin/machines", JsonSerializer.Serialize(new { id = "new4", ssh_key = Key, password = AlicePassword }));

        Assert.Equal(HttpStatusCode.Created, added.Status);
        Assert.StartsWith("restrict,command=", added.Json.GetProperty("authorized_key").GetString(), StringComparison.Ordinal);
        Assert.False(added.Json.TryGetProperty("token", out _));
    }

    // The forced command of authorized_keys cannot contain the backslashes of a Windows path.
    [UnixFact]
    public async Task ListMachines_ReportsStateOfRelayLine()
    {
        const string Key = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIBdj5yXu3BURNWMyHG4adJRZbNMDRH9qTU8s+GJqZBDo a";
        ApiResponse added = await _alice.PostAsync("/api/admin/machines", JsonSerializer.Serialize(new { id = "new4", ssh_key = Key, password = AlicePassword }));
        string line = added.Json.GetProperty("authorized_key").GetString()!;
        Assert.Equal("SHA256:bt/lXerSYkVsb6g9vytGsJCLioI0lO+rRjONP8kM0ro", _cluster.HubStore.MachineKeys()["new4"]);

        // The file does not exist yet; a machine registered with a token has no state.
        Assert.Equal("missing", await SshStateAsync("new4"));
        Assert.Null(await SshStateAsync("ws1"));

        await File.WriteAllLinesAsync(_cluster.AuthorizedKeysPath, [line], TestContext.Current.CancellationToken);
        Assert.Equal("installed", await SshStateAsync("new4"));

        // A copy of the key without a forced command lets the holder of the private key run commands.
        await File.AppendAllLinesAsync(_cluster.AuthorizedKeysPath, [Key], TestContext.Current.CancellationToken);
        Assert.Equal("shell_access", await SshStateAsync("new4"));
    }

    private async Task<string?> SshStateAsync(string machine)
    {
        JsonElement entry = (await _alice.GetAsync("/api/admin/machines")).Json.EnumerateArray().Single(m => m.GetProperty("id").GetString() == machine);
        return entry.TryGetProperty("ssh", out JsonElement ssh) && ssh.ValueKind == JsonValueKind.String ? ssh.GetString() : null;
    }

    [Theory]
    [InlineData("""{"id":"hub"}""")]
    [InlineData("""{"id":"../x"}""")]
    [InlineData("""{"id":"new4","ssh_key":"-----BEGIN OPENSSH PRIVATE KEY-----"}""")]
    public async Task AddMachine_InvalidRequest_IsRejected(string fields)
    {
        string body = fields.TrimEnd('}') + $$""","password":"{{AlicePassword}}"}""";
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.PostAsync("/api/admin/machines", body)).Status);
        Assert.DoesNotContain("new4", _cluster.HubStore.ListMachines());
    }

    [Fact]
    public async Task ReplaceToken_DisconnectsAndRevokesOldToken()
    {
        ApiResponse replaced = await _alice.PostAsync("/api/admin/machines/lab3/token", $$"""{"password":"{{AlicePassword}}"}""");

        Assert.Equal(HttpStatusCode.OK, replaced.Status);
        await TestCluster.WaitUntilAsync(() => Task.FromResult(Registry.Find("lab3") is null), "lab3 is disconnected");
        await Task.Delay(1_500, TestContext.Current.CancellationToken);
        Assert.Null(Registry.Find("lab3"));

        await _cluster.StopDaemonAsync("lab3");
        _cluster.WriteToken("lab3", replaced.Json.GetProperty("token").GetString()!);
        _cluster.StartDaemon("lab3");
        await WaitConnectedAsync("lab3");
    }

    [Fact]
    public async Task RemoveMachine_Disconnects()
    {
        ApiResponse removed = await _alice.PostAsync("/api/admin/machines/lab3/remove", $$"""{"password":"{{AlicePassword}}"}""");

        Assert.Equal(HttpStatusCode.NoContent, removed.Status);
        Assert.DoesNotContain("lab3", _cluster.HubStore.ListMachines());
        await TestCluster.WaitUntilAsync(() => Task.FromResult(Registry.Find("lab3") is null), "lab3 is disconnected");
    }

    [Fact]
    public async Task Owners_AddAndRemove()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await _alice.PostAsync("/api/admin/machines/lab3/owners", $$"""{"user":"bob","password":"{{AlicePassword}}"}""")).Status);
        Assert.Contains("lab3", _cluster.HubStore.OwnedMachines("bob"));
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.PostAsync("/api/admin/machines/lab3/owners", $$"""{"user":"nobody","password":"{{AlicePassword}}"}""")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await _alice.PostAsync("/api/admin/machines/lab3/owners/bob/remove", $$"""{"password":"{{AlicePassword}}"}""")).Status);
        Assert.DoesNotContain("lab3", _cluster.HubStore.OwnedMachines("bob"));
    }

    [Fact]
    public async Task Administrator_HasNoReviewRightsWithoutOwnership()
    {
        Assert.Empty((await _alice.GetAsync("/api/review/items")).Json.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.GetAsync("/api/machines/gpu2/policy")).Status);
    }

    [Fact]
    public async Task Messages_UserSeesOnlyOwnedMachinesAndAdministratorSeesAll()
    {
        string toGpu2 = await SendAsync("ws1", "claude", "codex@gpu2", "基准测试", "请运行全部数据集");
        string toLab3 = await SendAsync("ws1", "claude", "dsh@lab3", "private", "not for bob");

        JsonElement bobPage = (await _bob.GetAsync("/api/messages")).Json;
        JsonElement bobList = bobPage.GetProperty("items");
        Assert.Equal(1, bobPage.GetProperty("total").GetInt32());
        Assert.Equal([toGpu2], bobList.EnumerateArray().Select(m => m.GetProperty("id").GetString()));
        Assert.False(bobList[0].TryGetProperty("body", out _));
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.GetAsync($"/api/messages/{toLab3}")).Status);

        JsonElement detail = (await _bob.GetAsync($"/api/messages/{toGpu2}")).Json;
        Assert.Equal("请运行全部数据集", detail.GetProperty("body").GetString());
        Assert.Equal("codex@gpu2", detail.GetProperty("recipients")[0].GetProperty("address").GetString());

        JsonElement aliceList = (await _alice.GetAsync("/api/messages")).Json.GetProperty("items");
        Assert.Equal([toLab3, toGpu2], aliceList.EnumerateArray().Select(m => m.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Messages_FilterAndPage()
    {
        string first = await SendAsync("ws1", "claude", "codex@gpu2", "基准测试", "body one");
        string second = await SendAsync("lab3", "dsh", "codex@gpu2", "other", "body two");

        Assert.Equal([first], Ids(await _alice.GetAsync("/api/messages?q=%E5%9F%BA%E5%87%86")));
        Assert.Equal([first], Ids(await _alice.GetAsync("/api/messages?q=BODY%20ONE")));
        Assert.Equal([second], Ids(await _alice.GetAsync("/api/messages?machine=lab3")));
        Assert.Equal([second], Ids(await _alice.GetAsync("/api/messages?limit=1")));
        Assert.Equal([first], Ids(await _alice.GetAsync("/api/messages?limit=1&offset=1")));
        Assert.Empty(Ids(await _alice.GetAsync("/api/messages?offset=2")));
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.GetAsync("/api/messages?limit=500")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.GetAsync("/api/messages?offset=-1")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.GetAsync("/api/messages?offset=x")).Status);

        // The total counts every match, independent of the page.
        Assert.Equal(2, Total(await _alice.GetAsync("/api/messages?limit=1&offset=1")));
        Assert.Equal(2, Total(await _alice.GetAsync("/api/messages?offset=5")));
        Assert.Equal(1, Total(await _alice.GetAsync("/api/messages?machine=lab3&limit=1")));

        static string?[] Ids(ApiResponse response) => [.. response.Json.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetString())];
        static int Total(ApiResponse response) => response.Json.GetProperty("total").GetInt32();
    }

    [Fact]
    public async Task Messages_TextFilterPagesAndCountsOnlyMatches()
    {
        var ids = new List<string>();
        for (int i = 0; i < 5; i++)
        {
            ids.Add(await SendAsync("ws1", "claude", "codex@gpu2", i % 2 == 0 ? $"match {i}" : $"other {i}", "body"));
        }

        JsonElement first = (await _alice.GetAsync("/api/messages?q=match&limit=2")).Json;
        JsonElement second = (await _alice.GetAsync("/api/messages?q=match&limit=2&offset=2")).Json;

        // Matches newest first: 4, 2, 0.
        Assert.Equal(3, first.GetProperty("total").GetInt32());
        Assert.Equal(3, second.GetProperty("total").GetInt32());
        Assert.Equal([ids[4], ids[2]], first.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetString()));
        Assert.Equal([ids[0]], second.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Audit_ListsFileOperationsWithFilter()
    {
        await File.WriteAllTextAsync(Path.Combine(_shared, "a.txt"), "a", TestContext.Current.CancellationToken);
        Assert.Equal(0, (await _cluster.MailboxAsync("ws1", "claude", "fs", "cat", "gpu2:work/a.txt")).ExitCode);
        Assert.Equal(0, (await _cluster.MailboxAsync("lab3", "dsh", "fs", "ls", "gpu2:work")).ExitCode);

        JsonElement allPage = (await _alice.GetAsync("/api/admin/audit")).Json;
        Assert.Equal(2, allPage.GetProperty("total").GetInt32());
        JsonElement all = allPage.GetProperty("items");
        Assert.Equal(["lab3", "ws1"], all.EnumerateArray().Select(e => e.GetProperty("source").GetString()));

        JsonElement ws1 = (await _alice.GetAsync("/api/admin/audit?machine=ws1")).Json;
        Assert.Equal(1, ws1.GetProperty("total").GetInt32());
        JsonElement entry = Assert.Single(ws1.GetProperty("items").EnumerateArray());
        Assert.Equal(("claude", "gpu2", "a.txt"), (entry.GetProperty("agent").GetString(), entry.GetProperty("target").GetString(), entry.GetProperty("path").GetString()));

        JsonElement second = (await _alice.GetAsync("/api/admin/audit?limit=1&offset=1")).Json;
        Assert.Equal(2, second.GetProperty("total").GetInt32());
        Assert.Equal("ws1", Assert.Single(second.GetProperty("items").EnumerateArray()).GetProperty("source").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await _alice.GetAsync("/api/admin/audit?offset=-1")).Status);
    }

    [Fact]
    public async Task ChangePassword_RequiresCurrentPasswordAndEndsSession()
    {
        ApiResponse wrong = await _bob.PostAsync("/api/password", """{"password":"wrong-password","new_password":"password-new"}""");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.Status);

        ApiResponse changed = await _bob.PostAsync("/api/password", $$"""{"password":"{{BobPassword}}","new_password":"password-new"}""");
        Assert.Equal(HttpStatusCode.NoContent, changed.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _bob.GetAsync("/api/session")).Status);
        Assert.Equal(HttpStatusCode.OK, (await _bob.LoginAsync("bob", "password-new")).Status);
    }

    private Task WaitConnectedAsync(string machine) => TestCluster.WaitUntilAsync(
        () => Task.FromResult(Registry.Find(machine) is not null), $"{machine} connects");

    private async Task<string> SendAsync(string machine, string agent, string to, string subject, string body)
    {
        CliResult sent = await _cluster.MailboxAsync(machine, agent, "send", "--to", to, "--subject", subject, "--body", body);
        Assert.Equal(0, sent.ExitCode);
        string id = sent.FirstLine;
        await TestCluster.WaitUntilAsync(() => Task.FromResult(_cluster.HubStore.FindMessage(id, null) is not null), $"the hub stores {id}");
        return id;
    }
}
