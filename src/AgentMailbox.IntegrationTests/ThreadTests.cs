using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests <c>mailbox thread</c>, see <c>docs/Design.md</c> section 5.4.
/// </summary>
public sealed class ThreadTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
    }

    public async ValueTask DisposeAsync() => await _cluster.DisposeAsync();

    /// <summary>
    /// claude@ws1 sends a task to codex@gpu2 with dsh@gpu2 in copy. dsh replies to all, which is the default, codex replies to
    /// claude alone, and codex replies to dsh alone. Returns the identifiers in this order.
    /// </summary>
    private async Task<(string Task, string DshToAll, string CodexToClaude, string CodexToDsh)> ConverseAsync()
    {
        string task = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--cc", "dsh@gpu2", "--kind", "task",
            "--subject", "Benchmark", "--body", "task body")).FirstLine;
        await WaitInboxAsync("gpu2", "dsh", task);
        string dshToAll = (await _cluster.MailboxAsync("gpu2", "dsh", "reply", task, "--body", "dsh to all")).FirstLine;
        await WaitInboxAsync("gpu2", "codex", dshToAll);
        string codexToClaude = (await _cluster.MailboxAsync("gpu2", "codex", "reply", task, "--sender-only", "--body", "codex to claude")).FirstLine;
        string codexToDsh = (await _cluster.MailboxAsync("gpu2", "codex", "reply", dshToAll, "--sender-only", "--body", "codex to dsh only")).FirstLine;
        await WaitInboxAsync("ws1", "claude", codexToClaude);
        await WaitInboxAsync("gpu2", "dsh", codexToDsh);
        return (task, dshToAll, codexToClaude, codexToDsh);
    }

    [Fact]
    public async Task Thread_ListsMessagesOfAgentOnly_OldestFirst_AndMarksThemRead()
    {
        (string task, string dshToAll, string codexToClaude, string codexToDsh) = await ConverseAsync();

        CliResult result = await _cluster.MailboxAsync("ws1", "claude", "thread", codexToClaude);

        Assert.Equal(0, result.ExitCode);
        Assert.StartsWith($"Thread {task}: 3 messages", result.Output, StringComparison.Ordinal);
        int[] positions = [.. new[] { task, dshToAll, codexToClaude }.Select(id => result.Output.IndexOf($"Id:       {id}", StringComparison.Ordinal))];
        Assert.All(positions, p => Assert.True(p >= 0));
        Assert.Equal(positions.Order(), positions);
        Assert.Contains("===== sent =====", result.Output, StringComparison.Ordinal);
        Assert.Contains("codex to claude", result.Output, StringComparison.Ordinal);

        // A message of the thread between other agents is not in the mailbox of claude.
        Assert.DoesNotContain(codexToDsh, result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("codex to dsh only", result.Output, StringComparison.Ordinal);

        Assert.Equal("No messages.", (await _cluster.MailboxAsync("ws1", "claude", "inbox")).Output.Trim());
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "sent")).Output.Contains("claude@ws1 read", StringComparison.Ordinal),
            "the read state reaches the sender");
    }

    [Fact]
    public async Task Thread_AcceptsThreadId_AndLimitKeepsNewest()
    {
        (string task, string dshToAll, string _, string codexToDsh) = await ConverseAsync();

        CliResult result = await _cluster.MailboxAsync("gpu2", "dsh", "thread", "--limit", "1", task);

        Assert.Equal(0, result.ExitCode);
        Assert.StartsWith($"Thread {task}: 1 message", result.Output, StringComparison.Ordinal);
        Assert.Contains("2 older messages are omitted.", result.Output, StringComparison.Ordinal);
        Assert.Contains($"Id:       {codexToDsh}", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain($"Id:       {dshToAll}", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Thread_UnknownOrForeign_IsNotFound()
    {
        (string task, _, _, _) = await ConverseAsync();

        CliResult unknown = await _cluster.MailboxAsync("ws1", "claude", "thread", MessageId.New());
        CliResult foreign = await _cluster.MailboxAsync("ws1", "other", "thread", task);
        CliResult invalid = await _cluster.MailboxAsync("ws1", "claude", "thread", "../etc");

        Assert.All([unknown, foreign, invalid], r => Assert.NotEqual(0, r.ExitCode));
        Assert.Contains("not_found", foreign.Error, StringComparison.Ordinal);
        Assert.Contains("invalid_request", invalid.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reply_WithToAndCc_AddsAgentsToTheThread_WithoutDuplicates()
    {
        string task = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--kind", "task",
            "--subject", "Benchmark", "--body", "task body")).FirstLine;
        await WaitInboxAsync("gpu2", "codex", task);

        // codex adds gemini@ws1 and dsh@gpu2 to the thread. An address given twice appears once, as a primary recipient if given
        // as one.
        CliResult invite = await _cluster.MailboxAsync("gpu2", "codex", "reply", task, "--to", "gemini@ws1,claude@ws1", "--cc", "dsh@gpu2,gemini@ws1",
            "--body", "Gemini, the task above is to benchmark the loader.");
        Assert.Equal(0, invite.ExitCode);
        await WaitInboxAsync("ws1", "gemini", invite.FirstLine);
        await WaitInboxAsync("gpu2", "dsh", invite.FirstLine);

        string invitation = (await _cluster.MailboxAsync("ws1", "gemini", "read", invite.FirstLine)).Output;
        Assert.Contains("To:       claude@ws1, gemini@ws1\n", invitation.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("Cc:       dsh@gpu2\n", invitation.ReplaceLineEndings("\n"), StringComparison.Ordinal);

        // A reply from the added agent reaches every participant in the same thread by default.
        string answer = (await _cluster.MailboxAsync("ws1", "gemini", "reply", invite.FirstLine, "--body", "On it.")).FirstLine;
        await WaitInboxAsync("gpu2", "codex", answer);
        await WaitInboxAsync("gpu2", "dsh", answer);
        await WaitInboxAsync("ws1", "claude", answer);

        // The added agent sees the thread from its arrival on, not the earlier task.
        CliResult thread = await _cluster.MailboxAsync("ws1", "gemini", "thread", answer);
        Assert.StartsWith($"Thread {task}: 2 messages", thread.Output, StringComparison.Ordinal);
        Assert.Contains($"Thread {task}: 3 messages", (await _cluster.MailboxAsync("ws1", "claude", "thread", answer)).Output, StringComparison.Ordinal);
    }

    private Task WaitInboxAsync(string machine, string agent, string messageId) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machine, agent, "inbox", "--all")).Output.Contains(messageId, StringComparison.Ordinal),
        $"{messageId} reaches {agent}@{machine}");
}
