namespace AgentMailbox.IntegrationTests;

public sealed class MessagingTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    [Fact]
    public async Task Send_DeliversToRecipientInbox()
    {
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");

        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--kind", "task", "--subject", "Implement the loader", "--body", "Use 4 workers.");
        Assert.Equal(0, sent.ExitCode);
        string id = sent.FirstLine;

        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains(id, StringComparison.Ordinal),
            "the message reaches the inbox of codex@gpu2");

        CliResult read = await _cluster.MailboxAsync("gpu2", "codex", "read", id);
        Assert.Equal(0, read.ExitCode);
        Assert.Contains("From:     claude@ws1", read.Output, StringComparison.Ordinal);
        Assert.Contains("Kind:     task", read.Output, StringComparison.Ordinal);
        Assert.Contains("Use 4 workers.", read.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_ReportsReceiptToSender()
    {
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "ping")).FirstLine;
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output.Contains("codex@gpu2 delivered", StringComparison.Ordinal),
            "the sender sees the delivery");

        await _cluster.MailboxAsync("gpu2", "codex", "read", id);

        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output.Contains("codex@gpu2 read", StringComparison.Ordinal),
            "the sender sees the read receipt");
    }

    [Fact]
    public async Task Send_RecipientOffline_DeliversAfterRecipientStarts()
    {
        _cluster.StartDaemon("ws1");
        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "while you were away")).FirstLine;
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output.Contains("codex@gpu2 submitted", StringComparison.Ordinal),
            "the hub stores the message");

        _cluster.StartDaemon("gpu2");

        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains(id, StringComparison.Ordinal),
            "the message reaches the inbox after the recipient starts");
    }

    [Fact]
    public async Task Send_SenderDaemonRestarts_KeepsQueuedMessage()
    {
        // No daemon of gpu2 runs, and the hub stores the message for later delivery.
        RunningDaemon ws1 = _cluster.StartDaemon("ws1");
        await TestCluster.WaitUntilAsync(() => Task.FromResult(ws1.Host.Hub.IsConnected), "ws1 connects");
        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "persisted")).FirstLine;

        await _cluster.StopDaemonAsync("ws1");
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");

        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains(id, StringComparison.Ordinal),
            "the message reaches the inbox after the sender restarts");
    }

    [Fact]
    public async Task Reply_KeepsThreadAndAddressesSender()
    {
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
        string taskId = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--kind", "task", "--subject", "Fix the test")).FirstLine;
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains(taskId, StringComparison.Ordinal),
            "the task arrives");

        CliResult reply = await _cluster.MailboxAsync("gpu2", "codex", "reply", taskId, "--body", "Done.");
        Assert.Equal(0, reply.ExitCode);
        string replyId = reply.FirstLine;

        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("ws1", "claude", "inbox")).Output.Contains(replyId, StringComparison.Ordinal),
            "the reply arrives");
        CliResult read = await _cluster.MailboxAsync("ws1", "claude", "read", replyId);
        Assert.Contains($"Thread:   {taskId}", read.Output, StringComparison.Ordinal);
        Assert.Contains($"Reply-To: {taskId}", read.Output, StringComparison.Ordinal);
        Assert.Contains("Kind:     result", read.Output, StringComparison.Ordinal);
        Assert.Contains("Subject:  Re: Fix the test", read.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Send_UnknownMachine_IsReportedAsFailed()
    {
        _cluster.StartDaemon("ws1");

        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@nowhere", "--subject", "lost")).FirstLine;

        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output.Contains("unknown_machine", StringComparison.Ordinal),
            "the sender sees the rejection");
        Assert.Contains(id, (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Inbox_IsSeparatedByAgent()
    {
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
        string id = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "for codex only")).FirstLine;
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains(id, StringComparison.Ordinal),
            "the message arrives");

        Assert.DoesNotContain(id, (await _cluster.MailboxAsync("gpu2", "dsh", "inbox")).Output, StringComparison.Ordinal);
        Assert.Equal(1, (await _cluster.MailboxAsync("gpu2", "dsh", "read", id)).ExitCode);
    }

    [Fact]
    public async Task Send_InvalidRecipient_IsRejectedLocally()
    {
        _cluster.StartDaemon("ws1");

        CliResult result = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex", "--subject", "s");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("invalid_request", result.Error, StringComparison.Ordinal);
    }
}
