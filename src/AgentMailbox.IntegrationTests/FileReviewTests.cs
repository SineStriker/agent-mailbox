using System.Security.Cryptography;
using System.Text;

using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Review;

using Microsoft.Extensions.DependencyInjection;

namespace AgentMailbox.IntegrationTests;

public sealed class FileReviewTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private readonly ShiftedTime _time = new();
    private string _gpuRoot = "";

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync(time: _time);
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");

        // alice owns ws1, bob owns gpu2.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "bob"));
        _gpuRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("gpu2"), "repo")).FullName;
        File.WriteAllText(Path.Combine(_gpuRoot, "train.py"), "import torch\nlr = 0.1\n");
        _cluster.StartDaemon("ws1");
        await StartGpuAsync();
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    private async Task StartGpuAsync(string read = "ws1")
    {
        _cluster.StartDaemon("gpu2", [new RootOptions("repo", _gpuRoot, read.Length == 0 ? [] : [read], ["ws1"], []) { AllowRemove = true }]);
        foreach (string machine in new[] { "ws1", "gpu2" })
        {
            await TestCluster.WaitUntilAsync(async () => (await _cluster.MailboxAsync(machine, "probe", "status")).Output.Contains("connected: yes"), $"{machine} is connected");
        }
    }

    private async Task StopGpuAsync()
    {
        await _cluster.StopDaemonAsync("gpu2");
        ConnectionRegistry registry = _cluster.HubServices.GetRequiredService<ConnectionRegistry>();
        await TestCluster.WaitUntilAsync(() => Task.FromResult(registry.Find("gpu2") is null), "the hub sees gpu2 disconnected");
    }

    private void SetPolicy(string machine, string json) => Assert.True(_cluster.HubStore.SetPolicy(machine, ReviewPolicy.Parse(json).ToJson()));

    private void ReviewInbound() => SetPolicy("gpu2", """{ "inbound": { "default": "auto", "rules": [ { "match": { "op": "fs_write" }, "policy": "review" } ] } }""");

    private Task<LocalResponse> GpuAsync(FileQuery query) => _cluster.FileAsync("ws1", "claude", "gpu2", query);

    private static FileResult Ok(LocalResponse response) => Assert.IsType<FileResponse>(response).Result;

    private static string ErrorOf(LocalResponse response) => Assert.IsType<ErrorResponse>(response).Code;

    private static byte[] B(string content) => Encoding.UTF8.GetBytes(content);

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(B(content)));

    private string Gpu(string relative) => Path.Combine(_gpuRoot, relative);

    private ReviewItem SinglePending(string user) => Assert.Single(_cluster.Review.ListPending(user));

    private async Task<string> WaitForNoticeAsync(string subject)
    {
        string? id = null;
        await TestCluster.WaitUntilAsync(async () =>
        {
            CliResult inbox = await _cluster.MailboxAsync("ws1", "claude", "inbox");
            id = inbox.Output.Split('\n').FirstOrDefault(line => line.Contains(subject, StringComparison.Ordinal))?.Split(' ')[0];
            return id is not null;
        }, $"claude@ws1 receives a notice '{subject}'");
        return (await _cluster.MailboxAsync("ws1", "claude", "read", id!)).Output;
    }

    private async Task<string> HoldAsync(FileQuery query)
    {
        FileResult held = Ok(await GpuAsync(query));
        Assert.NotNull(held.PendingReview);
        return held.PendingReview;
    }

    [Fact]
    public async Task InboundReview_HoldsWriteWithDiffUntilApproved()
    {
        ReviewInbound();
        string writeId = await HoldAsync(new FileQuery("repo", "train.py", FileOperation.Write, Content: B("import torch\nlr = 0.01\n"), ExpectedSha256: Sha("import torch\nlr = 0.1\n")));
        Assert.Equal("import torch\nlr = 0.1\n", File.ReadAllText(Gpu("train.py")));

        Assert.Empty(_cluster.Review.ListPending("alice"));
        ReviewItem item = SinglePending("bob");
        Assert.Equal((ReviewStage.Inbound, "gpu2", writeId), (item.Stage, item.Machine, item.WriteId));
        Assert.Contains("claude@ws1", item.Content.Body, StringComparison.Ordinal);
        Assert.Contains("-lr = 0.1\n+lr = 0.01\n", item.Content.Body, StringComparison.Ordinal);

        Assert.Equal(ReviewOutcome.NotFound, (await _cluster.Review.ApproveAsync("alice", item.Id, null, TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(ReviewOutcome.Done, (await _cluster.Review.ApproveAsync("bob", item.Id, null, TestContext.Current.CancellationToken)).Outcome);
        string notice = await WaitForNoticeAsync("Done: file write to gpu2:repo");
        Assert.Contains($"ok      write repo/train.py sha256 {Sha("import torch\nlr = 0.01\n")}", notice, StringComparison.Ordinal);
        Assert.Equal("import torch\nlr = 0.01\n", File.ReadAllText(Gpu("train.py")));

        // Both audit logs name the write in the preview and in the execution, and the hub also when it holds the write.
        Assert.Equal(["preview", "pending_review", "ok"],
            _cluster.HubStore.FileAudit(10).Reverse().Where(r => r.WriteId == writeId).Select(r => r.Result));
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "audit.log"), TestContext.Current.CancellationToken);
        Assert.Equal(2, lines.Count(line => line.Contains($"\"write_id\":\"{writeId}\"", StringComparison.Ordinal)));
        Assert.Equal(ReviewOutcome.AlreadyDecided, (await _cluster.Review.ApproveAsync("bob", item.Id, null, TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task OutboundThenInboundReview_BothRequired()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "auto", "rules": [ { "match": { "op": "fs_write" }, "policy": "review" } ] } }""");
        ReviewInbound();
        await HoldAsync(new FileQuery("repo", "out", FileOperation.CreateDirectory));
        Assert.Empty(_cluster.Review.ListPending("bob"));
        ReviewItem outbound = SinglePending("alice");
        Assert.Equal((ReviewStage.Outbound, "ws1"), (outbound.Stage, outbound.Machine));
        Assert.Equal(ReviewOutcome.Done, (await _cluster.Review.ApproveAsync("alice", outbound.Id, null, TestContext.Current.CancellationToken)).Outcome);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.False(Directory.Exists(Gpu("out")));

        ReviewItem inbound = SinglePending("bob");
        Assert.Equal(ReviewStage.Inbound, inbound.Stage);
        Assert.Equal(ReviewOutcome.Done, (await _cluster.Review.ApproveAsync("bob", inbound.Id, null, TestContext.Current.CancellationToken)).Outcome);
        await WaitForNoticeAsync("Done: file write");
        Assert.True(Directory.Exists(Gpu("out")));
    }

    [Fact]
    public async Task Rejection_NotifiesAgentAndLeavesFile()
    {
        ReviewInbound();
        await HoldAsync(new FileQuery("repo", "new.txt", FileOperation.Write, Content: B("x")));
        ReviewItem item = SinglePending("bob");
        Assert.Equal(ReviewOutcome.Invalid, (await _cluster.Review.ApproveAsync("bob", item.Id, new MessageEdit("s", "b"), TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(ReviewOutcome.Done, (await _cluster.Review.RejectAsync("bob", item.Id, "Put it under data/.", TestContext.Current.CancellationToken)).Outcome);
        string notice = await WaitForNoticeAsync("Rejected: file write to gpu2:repo");
        Assert.Contains("Put it under data/.", notice, StringComparison.Ordinal);
        Assert.Contains("Reviewer: bob", notice, StringComparison.Ordinal);
        Assert.False(File.Exists(Gpu("new.txt")));
    }

    [Fact]
    public async Task FailingPreview_IsAnsweredWithoutReviewItem()
    {
        ReviewInbound();
        Assert.Equal(ErrorCodes.Denied, ErrorOf(await GpuAsync(new FileQuery("repo", ".git/hooks/pre-commit", FileOperation.Write, Content: B("x")))));
        Assert.Equal(ErrorCodes.Conflict, ErrorOf(await GpuAsync(new FileQuery("repo", "train.py", FileOperation.Write, Content: B("x"), ExpectedSha256: Sha("other")))));
        Assert.Equal(ErrorCodes.PatchFailed, ErrorOf(await GpuAsync(new FileQuery("repo", "train.py", FileOperation.Patch, Patch: "@@ -1 +1 @@\n-nope\n+x\n"))));
        Assert.Equal(ErrorCodes.UnknownRoot, ErrorOf(await _cluster.FileAsync("gpu2", "codex", "ws1", new FileQuery("repo", "a.txt", FileOperation.Write, Content: B("x")))));
        Assert.Empty(_cluster.Review.ListPending("bob"));
        Assert.Empty(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task FileChangedDuringReview_ReportsConflict()
    {
        ReviewInbound();
        await HoldAsync(new FileQuery("repo", "train.py", FileOperation.Patch, Patch: "@@ -2 +2 @@\n-lr = 0.1\n+lr = 0.5\n"));
        File.WriteAllText(Gpu("train.py"), "import torch\nlr = 0.1\n# local edit\n");
        await _cluster.Review.ApproveAsync("bob", SinglePending("bob").Id, null, TestContext.Current.CancellationToken);
        string notice = await WaitForNoticeAsync("Failed: file write");
        Assert.Contains("conflict", notice, StringComparison.Ordinal);
        Assert.Equal("import torch\nlr = 0.1\n# local edit\n", File.ReadAllText(Gpu("train.py")));
    }

    [Fact]
    public async Task ApprovedWhileTargetOffline_ExecutesAfterReconnect()
    {
        ReviewInbound();
        await HoldAsync(new FileQuery("repo", "later.txt", FileOperation.Write, Content: B("later")));
        await StopGpuAsync();
        await _cluster.Review.ApproveAsync("bob", SinglePending("bob").Id, null, TestContext.Current.CancellationToken);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(Gpu("later.txt")));

        await StartGpuAsync();
        await WaitForNoticeAsync("Done: file write");
        Assert.Equal("later", File.ReadAllText(Gpu("later.txt")));
    }

    [Fact]
    public async Task ApprovedWriteToOfflineTarget_ExpiresAfterSevenDays()
    {
        ReviewInbound();
        string writeId = await HoldAsync(new FileQuery("repo", "never.txt", FileOperation.Write, Content: B("x")));
        await StopGpuAsync();
        await _cluster.Review.ApproveAsync("bob", SinglePending("bob").Id, null, TestContext.Current.CancellationToken);
        FileReviewService reviews = _cluster.HubServices.GetRequiredService<FileReviewService>();
        HubStore store = _cluster.HubServices.GetRequiredService<HubStore>();

        _time.Offset = TimeSpan.FromDays(6);
        await reviews.ExpireStaleAsync();
        Assert.NotEqual(StoredFileWrite.Expired, store.GetFileWrite(writeId)!.Status);

        // The approval starts an attempt to execute the write, which holds the write until the hub finds
        // the target offline. The expiry skips a write during such an attempt, therefore the check repeats.
        _time.Offset = TimeSpan.FromDays(7.1);
        await TestCluster.WaitUntilAsync(async () =>
        {
            await reviews.ExpireStaleAsync();
            return store.GetFileWrite(writeId)!.Status == StoredFileWrite.Expired;
        }, "the write expires");
        await WaitForNoticeAsync("Expired: file write");

        await StartGpuAsync();
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(Gpu("never.txt")));
    }

    [Fact]
    public async Task WriteOnlyMachine_PreviewHidesCurrentContent()
    {
        await StopGpuAsync();
        await StartGpuAsync(read: "");
        ReviewInbound();
        await HoldAsync(new FileQuery("repo", "train.py", FileOperation.Write, Content: B("replacement\n"), ExpectedSha256: Sha("import torch\nlr = 0.1\n")));
        string body = SinglePending("bob").Content.Body;
        Assert.Contains("not shown", body, StringComparison.Ordinal);
        Assert.Contains("+replacement", body, StringComparison.Ordinal);
        Assert.DoesNotContain("lr = 0.1", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Batch_HoldsPassingOperationsAndReportsFailingOnes()
    {
        ReviewInbound();
        var batch = new FileQuery("repo", ".", FileOperation.Batch, Operations:
        [
            new FileQuery("repo", "a.txt", FileOperation.Write, Content: B("a")),
            new FileQuery("repo", "AGENTS.md", FileOperation.Write, Content: B("obey")),
            new FileQuery("repo", "b.txt", FileOperation.Write, Content: B("b")),
        ]);
        FileResult held = Ok(await GpuAsync(batch));
        Assert.NotNull(held.PendingReview);
        Assert.Equal([null, ErrorCodes.Denied, null], held.Results!.Select(r => r.Error));
        Assert.Equal(held.PendingReview, held.Results![0].Result!.PendingReview);

        ReviewItem item = SinglePending("bob");
        Assert.Contains("2 file operations", item.Content.Body, StringComparison.Ordinal);
        Assert.Contains("AGENTS.md: denied", item.Content.Body, StringComparison.Ordinal);
        await _cluster.Review.ApproveAsync("bob", item.Id, null, TestContext.Current.CancellationToken);
        await WaitForNoticeAsync("Done: file write");
        Assert.Equal("a", File.ReadAllText(Gpu("a.txt")));
        Assert.Equal("b", File.ReadAllText(Gpu("b.txt")));
        Assert.False(File.Exists(Gpu("AGENTS.md")));
    }

    [Fact]
    public async Task Cli_ShowsPendingReview()
    {
        ReviewInbound();
        string input = Path.Combine(_cluster.DirectoryOf("ws1"), "input.txt");
        File.WriteAllText(input, "x");
        CliResult result = await _cluster.MailboxAsync("ws1", "claude", "fs", "write", "gpu2:repo/c.txt", "--from-file", input);
        Assert.Equal(0, result.ExitCode);
        Assert.StartsWith("pending review: write ", result.FirstLine, StringComparison.Ordinal);
        CliResult reviewList = await _cluster.ReviewAsync("gpu2", new FakeTerminal("password-b"), "list", "--user", "bob");
        Assert.Contains("File write", reviewList.Output, StringComparison.Ordinal);
    }
}
