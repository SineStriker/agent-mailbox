using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Review;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the interactive review, <c>mailbox review</c> without a subcommand, end to end.
/// </summary>
public sealed class InteractiveReviewTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.SetPolicy("ws1", ReviewPolicy.Parse("""{ "outbound": { "default": "review" } }""").ToJson()));
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");

        // Review commands fail with hub_unavailable until the daemon has connected.
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("ws1", "claude", "status")).Output.Contains("connected: yes", StringComparison.Ordinal),
            "the daemon of ws1 is connected");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    /// <summary>
    /// Sends messages from claude@ws1 to codex@gpu2 and waits until all are held for review, in order.
    /// </summary>
    private async Task<List<string>> SendHeldAsync(params string[] subjects)
    {
        var ids = new List<string>();
        foreach (string subject in subjects)
        {
            CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", subject, "--body", "Body of " + subject);
            Assert.Equal(0, sent.ExitCode);
            ids.Add(sent.FirstLine);
            await TestCluster.WaitUntilAsync(
                () => Task.FromResult(_cluster.Review.ListPending("alice").Any(item => item.Content.Id == ids[^1])),
                $"{subject} is held for review");
        }

        return ids;
    }

    private Task WaitForInboxAsync(string machine, string agent, string text) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machine, agent, "inbox")).Output.Contains(text, StringComparison.Ordinal),
        $"the inbox of {agent}@{machine} contains {text}");

    private IEnumerable<string> PendingMessageIds() => _cluster.Review.ListPending("alice").Select(item => item.Content.Id);

    [Fact]
    public async Task ApproveRejectSkip_AsksForThePasswordOnce()
    {
        List<string> ids = await SendHeldAsync("First", "Second", "Third");
        var terminal = new FakeTerminal("password-a", null, "a", "r", "Too expensive.", "s");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(1, terminal.Prompts);
        Assert.Contains("Body of First", result.Output, StringComparison.Ordinal);
        Assert.Contains("[3/3]", result.Output, StringComparison.Ordinal);
        Assert.Contains("Done: 2 decided, 1 skipped.", result.Output, StringComparison.Ordinal);
        await WaitForInboxAsync("gpu2", "codex", ids[0]);
        await WaitForInboxAsync("ws1", "claude", "Rejected: Second");
        Assert.Equal([ids[2]], PendingMessageIds());
    }

    [Fact]
    public async Task Edit_ApprovesTheEditedMessage()
    {
        await SendHeldAsync("Original");
        var terminal = new FakeTerminal("password-a", text => text.Replace("Subject: Original", "Subject: Edited", StringComparison.Ordinal), "e");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(0, result.ExitCode);
        await WaitForInboxAsync("gpu2", "codex", "Edited");
        Assert.Empty(PendingMessageIds());
    }

    [Fact]
    public async Task UnchangedEdit_AsksAgain()
    {
        await SendHeldAsync("Original");
        var terminal = new FakeTerminal("password-a", text => text, "e", "a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("unchanged", result.Error, StringComparison.Ordinal);
        Assert.Equal(2, terminal.LinePrompts.Count);
        Assert.Empty(PendingMessageIds());
    }

    [Fact]
    public async Task UnknownChoice_AsksAgain()
    {
        await SendHeldAsync("Only");
        var terminal = new FakeTerminal("password-a", null, "x", "", "approve");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Enter a, e, r, s or q.", result.Error, StringComparison.Ordinal);
        Assert.Empty(PendingMessageIds());
    }

    [Fact]
    public async Task Quit_LeavesTheRemainingItemsPending()
    {
        List<string> ids = await SendHeldAsync("First", "Second");
        var terminal = new FakeTerminal("password-a", null, "a", "q");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Stopped: 1 decided", result.Output, StringComparison.Ordinal);
        Assert.Equal([ids[1]], PendingMessageIds());
    }

    [Fact]
    public async Task EndOfInputOrIdleTimeout_StopsWithoutDeciding()
    {
        List<string> ids = await SendHeldAsync("Only");
        var terminal = new FakeTerminal("password-a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(0, result.ExitCode);
        Assert.Contains("No input for 15 minutes", result.Output, StringComparison.Ordinal);
        Assert.Equal(ids, PendingMessageIds());
    }

    [Fact]
    public async Task NoPendingItems_ExitsAtOnce()
    {
        var terminal = new FakeTerminal("password-a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal((0, "No pending review items."), (result.ExitCode, result.FirstLine));
        Assert.Empty(terminal.LinePrompts);
    }

    [Fact]
    public async Task WrongPassword_ShowsNothing()
    {
        await SendHeldAsync("Secret subject");
        var terminal = new FakeTerminal("password-b", null, "a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("unauthorized", result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret subject", result.Output, StringComparison.Ordinal);
        Assert.Empty(terminal.LinePrompts);
        Assert.Single(PendingMessageIds());
    }

    [Fact]
    public async Task NoTerminal_IsRefused()
    {
        await SendHeldAsync("Only");
        var terminal = new FakeTerminal(null, null, "a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice");

        Assert.Equal(1, result.ExitCode);
        Assert.Contains("not a terminal", result.Error, StringComparison.Ordinal);
        Assert.Single(PendingMessageIds());
    }

    [Fact]
    public async Task Json_IsAUsageError()
    {
        var terminal = new FakeTerminal("password-a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, "--user", "alice", "--json");

        Assert.Equal(2, result.ExitCode);
        Assert.Equal(0, terminal.Prompts);
    }
}
