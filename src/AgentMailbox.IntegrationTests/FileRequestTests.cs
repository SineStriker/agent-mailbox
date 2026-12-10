using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.IntegrationTests;

public sealed class FileRequestTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private string _gpuRoot = "";
    private string _wsRoot = "";

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync(fileRequestTimeout: TimeSpan.FromSeconds(1));
        foreach (string machine in new[] { "ws1", "gpu2", "ws3" })
        {
            _cluster.RegisterMachine(machine);
        }

        _gpuRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("gpu2"), "repo")).FullName;
        _wsRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("ws1"), "notes")).FullName;
        Directory.CreateDirectory(Path.Combine(_gpuRoot, "src"));
        File.WriteAllText(Path.Combine(_gpuRoot, "src", "train.py"), "import torch\ndef load_data():\n    pass\n");
        File.WriteAllText(Path.Combine(_wsRoot, "todo.md"), "local note\n");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    private static RootOptions Root(string name, string path, params string[] readers) => new(name, path, readers, [], []);

    private void StartGpu(int maxRequestsPerMinute = DaemonConfig.DefaultMaxRequestsPerMinute) =>
        _cluster.StartDaemon("gpu2", [Root("repo", _gpuRoot, "ws1")], maxRequestsPerMinute);

    private async Task StartWsAsync(params string[] machines)
    {
        foreach (string machine in machines)
        {
            _cluster.StartDaemon(machine, machine == "ws1" ? [Root("notes", _wsRoot, "ws1")] : null);
        }

        await WaitConnectedAsync(machines);
    }

    private async Task WaitConnectedAsync(params string[] machines)
    {
        foreach (string machine in machines)
        {
            await TestCluster.WaitUntilAsync(async () => (await _cluster.MailboxAsync(machine, "probe", "status")).Output.Contains("connected: yes"), $"{machine} is connected");
        }
    }

    private static FileResult Ok(LocalResponse response) => Assert.IsType<FileResponse>(response).Result;

    private static string ErrorOf(LocalResponse response) => Assert.IsType<ErrorResponse>(response).Code;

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

    [Fact]
    public async Task RemoteOperations_ReturnResultsFromTarget()
    {
        StartGpu();
        await StartWsAsync("ws1");
        await WaitConnectedAsync("gpu2");

        FileResult stat = Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "src/train.py", FileOperation.Stat)));
        Assert.Equal(FileEntryKind.File, stat.Status!.Kind);
        Assert.NotNull(stat.Status.Sha256);

        FileResult list = Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", ".", FileOperation.List, Depth: 5)));
        Assert.Equal(["src", "src/train.py"], list.Entries!.Select(e => e.Path));

        FileResult read = Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "src/train.py", FileOperation.Read)));
        Assert.Equal("import torch\ndef load_data():\n    pass\n", Encoding.UTF8.GetString(read.Data!));
        Assert.Equal(stat.Status.Sha256, read.Sha256);

        FileResult lines = Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "src/train.py", FileOperation.ReadLines, FirstLine: 2, LastLine: 2)));
        Assert.Equal(["def load_data():"], lines.Lines);

        FileResult search = Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", ".", FileOperation.Search, Pattern: "def load_", Include: "*.py")));
        Assert.Equal(("src/train.py", 2), (search.Matches!.Single().Path, search.Matches!.Single().Line));
    }

    [Fact]
    public async Task MachineWithoutReadAccess_GetsUnknownRoot()
    {
        StartGpu();
        await StartWsAsync("ws1", "ws3");
        await WaitConnectedAsync("gpu2");

        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await _cluster.FileAsync("ws3", "codex", "gpu2", new FileQuery("repo", "src/train.py", FileOperation.Read))));
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("other", ".", FileOperation.List))));
    }

    [Fact]
    public async Task PathEscape_IsRejectedByTarget()
    {
        StartGpu();
        await StartWsAsync("ws1");
        await WaitConnectedAsync("gpu2");

        Assert.Equal(ErrorCodes.InvalidPath, ErrorOf(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "../token", FileOperation.Read))));
        Assert.Equal(ErrorCodes.InvalidPath, ErrorOf(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "/etc/passwd", FileOperation.Read))));
    }

    [Fact]
    public async Task UnknownOrOfflineTarget_IsReportedByHub()
    {
        await StartWsAsync("ws1");

        Assert.Equal(ErrorCodes.TargetOffline, ErrorOf(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", ".", FileOperation.List))));
        Assert.Equal(ErrorCodes.UnknownMachine, ErrorOf(await _cluster.FileAsync("ws1", "claude", "nowhere", new FileQuery("repo", ".", FileOperation.List))));
    }

    [Fact]
    public async Task LocalRequest_IsServedWithoutHubAndChecksPermissions()
    {
        await StartWsAsync("ws1");
        await _cluster.StopHubAsync();

        FileResult read = Ok(await _cluster.FileAsync("ws1", "claude", "ws1", new FileQuery("notes", "todo.md", FileOperation.Read)));
        Assert.Equal("local note\n", Encoding.UTF8.GetString(read.Data!));
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await _cluster.FileAsync("ws1", "claude", "ws1", new FileQuery("missing", ".", FileOperation.List))));
    }

    [Fact]
    public async Task LocalRequest_ForRootWithoutOwnMachine_IsRejected()
    {
        _cluster.StartDaemon("gpu2", [Root("repo", _gpuRoot, "ws1")]);
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await _cluster.FileAsync("gpu2", "codex", "gpu2", new FileQuery("repo", ".", FileOperation.List))));
    }

    [Fact]
    public async Task Requests_AreAuditedOnTargetAndHub()
    {
        StartGpu();
        await StartWsAsync("ws1");
        await WaitConnectedAsync("gpu2");

        FileResult read = Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "src/train.py", FileOperation.Read)));
        ErrorOf(await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "missing.txt", FileOperation.Read)));

        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "audit.log"), TestContext.Current.CancellationToken);
        Assert.Equal(2, lines.Length);
        using (JsonDocument first = JsonDocument.Parse(lines[0]))
        {
            JsonElement entry = first.RootElement;
            Assert.Equal("ws1", entry.GetProperty("source").GetString());
            Assert.Equal("claude", entry.GetProperty("agent").GetString());
            Assert.Equal("repo", entry.GetProperty("root").GetString());
            Assert.Equal("read", entry.GetProperty("operation").GetString());
            Assert.Equal("src/train.py", entry.GetProperty("path").GetString());
            Assert.Equal("ok", entry.GetProperty("result").GetString());
            Assert.Equal(read.Sha256, entry.GetProperty("sha256").GetString());
        }

        using (JsonDocument second = JsonDocument.Parse(lines[1]))
        {
            Assert.Equal(ErrorCodes.NotFound, second.RootElement.GetProperty("result").GetString());
        }

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "audit.log")));
        }

        IReadOnlyList<FileAuditRecord> hub = _cluster.HubStore.FileAudit(10);
        Assert.Equal(2, hub.Count);
        Assert.Equal(("ws1", "claude", "gpu2", "repo", "read", "missing.txt", ErrorCodes.NotFound),
            (hub[0].Source, hub[0].Agent, hub[0].Target, hub[0].Root, hub[0].Operation, hub[0].Path, hub[0].Result));
        Assert.Equal(("src/train.py", "ok", read.Sha256), (hub[1].Path, hub[1].Result, hub[1].Sha256));
    }

    [Fact]
    public async Task LocalRequest_IsAuditedOnlyLocally()
    {
        await StartWsAsync("ws1");
        Ok(await _cluster.FileAsync("ws1", "claude", "ws1", new FileQuery("notes", "todo.md", FileOperation.Stat)));
        Assert.Single(await File.ReadAllLinesAsync(Path.Combine(_cluster.DirectoryOf("ws1"), "data", "audit.log"), TestContext.Current.CancellationToken));
        Assert.Empty(_cluster.HubStore.FileAudit(10));
    }

    [Fact]
    public async Task RequestsOverLimit_AreRateLimited()
    {
        StartGpu(maxRequestsPerMinute: 2);
        await StartWsAsync("ws1");
        await WaitConnectedAsync("gpu2");
        var query = new FileQuery("repo", ".", FileOperation.List);

        Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", query));
        Ok(await _cluster.FileAsync("ws1", "claude", "gpu2", query));
        Assert.Equal(ErrorCodes.RateLimited, ErrorOf(await _cluster.FileAsync("ws1", "claude", "gpu2", query)));
    }

    [Fact]
    public async Task ForgedSource_IsReplacedByHub()
    {
        // gpu2 grants read access to ws1 only. A daemon holding the token of ws3 claims to be ws1.
        StartGpu();
        await WaitConnectedAsync("gpu2");
        FrameChannel ws3 = await ConnectRawAsync("ws3");
        var forged = new FileRequestFrame("r1", "codex", "gpu2", new FileQuery("repo", "src/train.py", FileOperation.Read), Source: "ws1");
        await ws3.SendAsync(forged, TestContext.Current.CancellationToken);

        FileResponseFrame response = Assert.IsType<FileResponseFrame>(await ws3.ReceiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal("r1", response.RequestId);
        Assert.Equal(ErrorCodes.UnknownRoot, response.Error);
        Assert.Null(response.Result);
    }

    [Fact]
    public async Task ResponseFromAnotherMachine_IsIgnored()
    {
        // ws1 asks gpu2. ws3 sends a response carrying the identifier that the hub assigned.
        FrameChannel ws1 = await ConnectRawAsync("ws1");
        FrameChannel gpu2 = await ConnectRawAsync("gpu2");
        FrameChannel ws3 = await ConnectRawAsync("ws3");
        await ws1.SendAsync(new FileRequestFrame("r1", "claude", "gpu2", new FileQuery("repo", ".", FileOperation.List)), TestContext.Current.CancellationToken);
        FileRequestFrame forwarded = Assert.IsType<FileRequestFrame>(await gpu2.ReceiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal("ws1", forwarded.Source);
        Assert.NotEqual("r1", forwarded.RequestId);

        var injected = new FileResult(Entries: [new FileEntryInfo("injected", FileEntryKind.File)]);
        await ws3.SendAsync(new FileResponseFrame(forwarded.RequestId, Result: injected), TestContext.Current.CancellationToken);

        // The hub handles the frames of one session in order. The answer to this request therefore
        // arrives only after the hub has handled the injected response.
        await ws3.SendAsync(new FileRequestFrame("barrier", "codex", "nowhere", new FileQuery("repo", ".", FileOperation.List)), TestContext.Current.CancellationToken);
        Assert.Equal("barrier", Assert.IsType<FileResponseFrame>(await ws3.ReceiveAsync(TestContext.Current.CancellationToken)).RequestId);

        var genuine = new FileResult(Entries: [new FileEntryInfo("genuine", FileEntryKind.File)]);
        await gpu2.SendAsync(new FileResponseFrame(forwarded.RequestId, Result: genuine), TestContext.Current.CancellationToken);

        FileResponseFrame response = Assert.IsType<FileResponseFrame>(await ws1.ReceiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal("r1", response.RequestId);
        Assert.Equal("genuine", response.Result!.Entries!.Single().Path);
    }

    [Fact]
    public async Task SilentTarget_TimesOut()
    {
        FrameChannel ws1 = await ConnectRawAsync("ws1");
        FrameChannel gpu2 = await ConnectRawAsync("gpu2");
        await ws1.SendAsync(new FileRequestFrame("r1", "claude", "gpu2", new FileQuery("repo", ".", FileOperation.List)), TestContext.Current.CancellationToken);
        Assert.IsType<FileRequestFrame>(await gpu2.ReceiveAsync(TestContext.Current.CancellationToken));

        FileResponseFrame response = Assert.IsType<FileResponseFrame>(await ws1.ReceiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal(ErrorCodes.Timeout, response.Error);
        Assert.Equal(ErrorCodes.Timeout, _cluster.HubStore.FileAudit(1).Single().Result);
    }
}
