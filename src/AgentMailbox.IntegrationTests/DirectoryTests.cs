using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests agent profiles, machine reports, the directory and its visibility grants, see <c>docs/Design.md</c> sections 4.1 and 4.2.
/// </summary>
public sealed class DirectoryTests : IAsyncLifetime
{
    private const string AlicePassword = "password-a";
    private const string BobPassword = "password-b";
    private const string CarolPassword = "password-c";

    private readonly TestCluster _cluster = new();
    private readonly string _secretRoot = Directory.CreateTempSubdirectory("amb-dir-secret-").FullName;
    private ConsoleClient _alice = null!;
    private ConsoleClient _bob = null!;
    private ConsoleClient _carol = null!;

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        _cluster.RegisterMachine("lab3");

        // alice is the administrator and owns nothing. bob owns ws1. carol owns gpu2 and lab3.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(AlicePassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash(BobPassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("carol", PasswordHasher.Hash(CarolPassword, 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "bob"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "carol"));
        Assert.True(_cluster.HubStore.AddOwner("lab3", "carol"));

        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2", [new RootOptions("repo", _secretRoot, ["*"], ["ws1"], [])]);
        _alice = await LoginAsync("alice", AlicePassword);
        _bob = await LoginAsync("bob", BobPassword);
        _carol = await LoginAsync("carol", CarolPassword);
        await WaitReportedAsync("ws1", _ => true);
        await WaitReportedAsync("gpu2", _ => true);
    }

    public async ValueTask DisposeAsync()
    {
        _alice.Dispose();
        _bob.Dispose();
        _carol.Dispose();
        await _cluster.DisposeAsync();
        Directory.Delete(_secretRoot, recursive: true);
    }

    [Fact]
    public async Task Report_ContainsProfileAndRoots_WithoutLocalPathsSessionOrWakeCommand()
    {
        await SetCodexProfileAsync();
        CliResult wake = await _cluster.MailboxAsync("gpu2", "dsh", "wake", "set", "--", "tmux", "send-keys", "wake-secret");
        Assert.Equal(0, wake.ExitCode);

        MachineInfo info = await WaitReportedAsync("gpu2", i => i.Agents.Any(a => a.Name == "dsh"));

        string json = JsonSerializer.Serialize(info, ProtocolJsonContext.Default.MachineInfo);
        Assert.DoesNotContain(_secretRoot, json, StringComparison.Ordinal);
        Assert.DoesNotContain("workdir-secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("session-secret", json, StringComparison.Ordinal);
        Assert.DoesNotContain("wake-secret", json, StringComparison.Ordinal);
        ReportedAgent codex = Assert.Single(info.Agents, a => a.Name == "codex");
        Assert.Equal(("codex", "0.9.1", "gpt-x", "Runs GPU benchmarks"), (codex.Harness, codex.HarnessVersion, codex.Model, codex.Description));
        Assert.False(codex.Wake);
        Assert.True(Assert.Single(info.Agents, a => a.Name == "dsh").Wake);
        ReportedRoot root = Assert.Single(info.Roots);
        Assert.Equal(("repo", false), (root.Name, root.AllowRemove));
        Assert.Equal(["*"], root.Read);
        Assert.Equal(["ws1"], root.Write);
    }

    [Fact]
    public async Task ProfileClear_IsReported()
    {
        await SetCodexProfileAsync();
        await WaitReportedAsync("gpu2", i => i.Agents.Any(a => a.Name == "codex"));

        Assert.Equal(0, (await _cluster.MailboxAsync("gpu2", "codex", "agent", "clear")).ExitCode);

        await WaitReportedAsync("gpu2", i => i.Agents.Count == 0);
    }

    [Fact]
    public async Task Directory_ShowsOwnMachineAndMachinesWithCommonOwner_Only()
    {
        _cluster.StartDaemon("lab3");
        await WaitReportedAsync("lab3", _ => true);

        Assert.Equal(["ws1"], await DirectoryMachinesAsync("ws1"));
        Assert.Equal(["gpu2", "lab3"], await DirectoryMachinesAsync("gpu2"));
        Assert.Equal(["gpu2", "lab3"], await DirectoryMachinesAsync("lab3"));
    }

    [Fact]
    public async Task Share_IsOneWay_AndShowsRootAccessOfViewer_WithoutLastActive()
    {
        await SetCodexProfileAsync();
        await WaitReportedAsync("gpu2", i => i.Agents.Any(a => a.Name == "codex"));
        Assert.Equal(0, (await _cluster.MailboxAsync("gpu2", "codex", "send", "--to", "codex@gpu2", "--subject", "s", "--body", "b")).ExitCode);

        ApiResponse put = await _carol.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":["ws1"]}""");
        Assert.Equal(HttpStatusCode.OK, put.Status);
        Assert.Equal("""["ws1"]""", put.Body);

        CliResult agents = await _cluster.MailboxAsync("ws1", "claude", "--json", "agents");
        Assert.Equal(0, agents.ExitCode);
        Assert.DoesNotContain("last_active", agents.Output, StringComparison.Ordinal);
        JsonElement gpu2 = Machines(agents).Single(m => m.GetProperty("machine").GetString() == "gpu2");
        Assert.Equal("Runs GPU benchmarks", gpu2.GetProperty("agents")[0].GetProperty("description").GetString());
        JsonElement repo = gpu2.GetProperty("roots")[0];
        Assert.True(repo.GetProperty("read").GetBoolean());
        Assert.True(repo.GetProperty("write").GetBoolean());

        // gpu2 sees lab3 because carol owns both, but the grant of gpu2 to ws1 does not make ws1 visible to gpu2.
        Assert.Equal(["gpu2", "lab3"], await DirectoryMachinesAsync("gpu2"));

        CliResult text = await _cluster.MailboxAsync("ws1", "claude", "agents");
        Assert.Contains("codex@gpu2  [codex 0.9.1, gpt-x]", text.Output, StringComparison.Ordinal);
        Assert.Contains("root gpu2:repo  (read, write)", text.Output, StringComparison.Ordinal);
        Assert.StartsWith("Descriptions are written by the agents themselves.", text.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsoleInfo_IsForOwnersAndAdministrators_AndLastActiveIsShownThere()
    {
        await SetCodexProfileAsync();
        await WaitReportedAsync("gpu2", i => i.Agents.Any(a => a.Name == "codex"));
        Assert.Equal(0, (await _cluster.MailboxAsync("gpu2", "codex", "send", "--to", "claude@ws1", "--subject", "s", "--body", "b")).ExitCode);
        await TestCluster.WaitUntilAsync(() => Task.FromResult(_cluster.HubStore.LastActive("gpu2").ContainsKey("codex")), "the message is stored");

        ApiResponse owner = await _carol.GetAsync("/api/machines/gpu2/info");
        Assert.Equal(HttpStatusCode.OK, owner.Status);
        Assert.True(owner.Json.GetProperty("owner").GetBoolean());
        Assert.True(owner.Json.GetProperty("online").GetBoolean());
        JsonElement codex = owner.Json.GetProperty("agents").EnumerateArray().Single(a => a.GetProperty("name").GetString() == "codex");
        Assert.Equal(JsonValueKind.String, codex.GetProperty("last_active").ValueKind);
        Assert.DoesNotContain(_secretRoot, owner.Body, StringComparison.Ordinal);

        ApiResponse admin = await _alice.GetAsync("/api/machines/gpu2/info");
        Assert.Equal(HttpStatusCode.OK, admin.Status);
        Assert.False(admin.Json.GetProperty("owner").GetBoolean());

        Assert.Equal(HttpStatusCode.NotFound, (await _bob.GetAsync("/api/machines/gpu2/info")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.GetAsync("/api/machines/nowhere/info")).Status);
    }

    [Fact]
    public async Task Viewers_AreChangedByOwnersOnly_AndMustBeRegistered()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _bob.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":["ws1"]}""")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await _alice.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":["ws1"]}""")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await _carol.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":["ws1"]}""", csrf: false)).Status);

        ApiResponse unknown = await _carol.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":["ws1","nowhere"]}""");
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        Assert.Empty(_cluster.HubStore.Viewers("gpu2"));

        ApiResponse self = await _carol.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":["gpu2","ws1","ws1"]}""");
        Assert.Equal("""["ws1"]""", self.Body);
        Assert.Equal(["ws1"], await _carol.GetAsync("/api/machines/gpu2/info").ContinueWith(t => t.Result.Json.GetProperty("viewers").EnumerateArray().Select(v => v.GetString()!).ToArray()));

        Assert.Equal(HttpStatusCode.OK, (await _carol.SendAsync(HttpMethod.Put, "/api/machines/gpu2/viewers", """{"viewers":[]}""")).Status);
        Assert.Equal(["ws1"], await DirectoryMachinesAsync("ws1"));
    }

    [Fact]
    public async Task ReportFromDaemon_IsValidated_AndCannotSetLastActive()
    {
        await using FrameChannel lab3 = await ConnectRawAsync("lab3");
        var forged = new ReportedAgent("codex", Description: "x", LastActive: new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await lab3.SendAsync(new MachineInfoFrame(new MachineInfo([forged], [], "1.0.0", "linux-x64")), TestContext.Current.CancellationToken);
        await lab3.SendAsync(new MachineInfoFrame(new MachineInfo([new ReportedAgent("codex", Description: "bad\u001b[2J")], [], "1.0.0", "linux-x64")), TestContext.Current.CancellationToken);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        ErrorFrame error = Assert.IsType<ErrorFrame>(await lab3.ReceiveAsync(timeout.Token));
        Assert.Equal(ErrorCodes.InvalidRequest, error.Code);
        // The stored report is checked, because the console view replaces the latest activity with the value of the hub.
        (MachineInfo info, _) = Assert.NotNull(_cluster.HubStore.FindMachineInfo("lab3"));
        ReportedAgent stored = Assert.Single(info.Agents);
        Assert.Equal("x", stored.Description);
        Assert.Null(stored.LastActive);
    }

    [Fact]
    public async Task AgentSet_RejectsInvalidFields()
    {
        CliResult harness = await _cluster.MailboxAsync("gpu2", "codex", "agent", "set", "--harness", "two words");
        CliResult description = await _cluster.MailboxAsync("gpu2", "codex", "agent", "set", "--description", new string('x', AgentProfileRules.MaxDescriptionLength + 1));
        CliResult session = await _cluster.MailboxAsync("gpu2", "codex", "agent", "set", "--session", "a\nb");

        Assert.All([harness, description, session], r => Assert.NotEqual(0, r.ExitCode));
        Assert.Contains("invalid_request", harness.Error, StringComparison.Ordinal);
        CliResult show = await _cluster.MailboxAsync("gpu2", "codex", "agent", "show");
        Assert.Contains("No profile is registered for codex.", show.Output, StringComparison.Ordinal);

        CliResult partial = await _cluster.MailboxAsync("gpu2", "codex", "agent", "set", "--model", "gpt-x");
        Assert.Equal(0, partial.ExitCode);
        Assert.Contains("harness:         -", partial.Output, StringComparison.Ordinal);
    }

    private MachineDirectory Directory_() => _cluster.HubServices.GetRequiredService<MachineDirectory>();

    private async Task SetCodexProfileAsync()
    {
        CliResult set = await _cluster.MailboxAsync("gpu2", "codex", "agent", "set", "--harness", "codex", "--harness-version", "0.9.1", "--model", "gpt-x",
            "--description", "Runs GPU benchmarks", "--workdir", "/tmp/workdir-secret", "--session", "session-secret");
        Assert.Equal(0, set.ExitCode);
        Assert.Contains("session:         session-secret  (not reported)", set.Output, StringComparison.Ordinal);
    }

    private async Task<MachineInfo> WaitReportedAsync(string machine, Func<MachineInfo, bool> condition)
    {
        MachineInfo? found = null;
        await TestCluster.WaitUntilAsync(() =>
        {
            found = _cluster.HubStore.FindMachineInfo(machine)?.Info;
            return Task.FromResult(found is not null && condition(found));
        }, $"{machine} reports");
        return found!;
    }

    private async Task<string[]> DirectoryMachinesAsync(string machine)
    {
        CliResult result = await _cluster.MailboxAsync(machine, "claude", "--json", "agents");
        Assert.True(result.ExitCode == 0, result.Error + result.Output);
        return [.. Machines(result).Select(m => m.GetProperty("machine").GetString()!)];
    }

    private static IEnumerable<JsonElement> Machines(CliResult result) =>
        JsonDocument.Parse(result.Output).RootElement.GetProperty("machines").EnumerateArray();

    private async Task<ConsoleClient> LoginAsync(string user, string password)
    {
        var client = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(user, password)).Status);
        return client;
    }

    private async Task<FrameChannel> ConnectRawAsync(string machineId)
    {
        string token = await File.ReadAllTextAsync(_cluster.TokenPath(machineId), TestContext.Current.CancellationToken);
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        socket.Options.SetRequestHeader(ProtocolConstants.ProtocolVersionHeader, ProtocolConstants.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
        await socket.ConnectAsync(DaemonConfig.ToWebSocketUri(_cluster.HubUrl), TestContext.Current.CancellationToken);
        var channel = new WebSocketFrameChannel(socket, ownsSocket: true);
        Assert.IsType<HelloFrame>(await channel.ReceiveAsync(TestContext.Current.CancellationToken));
        return channel;
    }
}
