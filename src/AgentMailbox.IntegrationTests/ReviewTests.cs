using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.IntegrationTests;

public sealed class ReviewTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");

        // alice owns ws1, bob owns gpu2.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "bob"));
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    private void SetPolicy(string machine, string json) =>
        Assert.True(_cluster.HubStore.SetPolicy(machine, ReviewPolicy.Parse(json).ToJson()));

    private async Task<string> SendAsync(string subject = "Run the benchmark", string body = "Use the full dataset.")
    {
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--kind", "task", "--subject", subject, "--body", body);
        Assert.Equal(0, sent.ExitCode);
        return sent.FirstLine;
    }

    private Task WaitForSentStateAsync(string state) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output.Contains($"codex@gpu2 {state}", StringComparison.Ordinal),
        $"the sender sees the state {state}");

    private Task WaitForInboxAsync(string machine, string agent, string text) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machine, agent, "inbox")).Output.Contains(text, StringComparison.Ordinal),
        $"the inbox of {agent}@{machine} contains {text}");

    private ReviewItem SinglePending(string user) => Assert.Single(_cluster.Review.ListPending(user));

    [Fact]
    public async Task OutboundReview_HoldsMessageUntilOwnerApproves()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        string id = await SendAsync();
        await WaitForSentStateAsync("outbound_review");
        Assert.DoesNotContain(id, (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output, StringComparison.Ordinal);

        ReviewItem item = SinglePending("alice");
        Assert.Equal((ReviewStage.Outbound, id), (item.Stage, item.Content.Id));
        ReviewResult result = await _cluster.Review.ApproveAsync("alice", item.Id, TestContext.Current.CancellationToken);

        Assert.Equal(ReviewOutcome.Done, result.Outcome);
        await WaitForInboxAsync("gpu2", "codex", id);
        await WaitForSentStateAsync("delivered");
    }

    [Fact]
    public async Task OutboundReview_NonOwnerCannotApprove()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        string id = await SendAsync();
        await WaitForSentStateAsync("outbound_review");
        string itemId = SinglePending("alice").Id;

        Assert.Empty(_cluster.Review.ListPending("bob"));
        ReviewResult result = await _cluster.Review.ApproveAsync("bob", itemId, TestContext.Current.CancellationToken);

        Assert.Equal(ReviewOutcome.NotFound, result.Outcome);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(id, (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output, StringComparison.Ordinal);
        Assert.Contains("codex@gpu2 outbound_review", (await _cluster.MailboxAsync("ws1", "claude", "sent")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OutboundReject_SendsNoticeToSender()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        string id = await SendAsync();
        await WaitForSentStateAsync("outbound_review");

        await _cluster.Review.RejectAsync("alice", SinglePending("alice").Id, "Ask before running it.", TestContext.Current.CancellationToken);

        await WaitForSentStateAsync("rejected");
        await WaitForInboxAsync("ws1", "claude", "review@hub");
        string noticeId = (await _cluster.MailboxAsync("ws1", "claude", "inbox")).Output.Split(' ', 2)[0];
        CliResult notice = await _cluster.MailboxAsync("ws1", "claude", "read", noticeId);
        Assert.Contains("Subject:  Rejected: Run the benchmark", notice.Output, StringComparison.Ordinal);
        Assert.Contains("Reviewer: alice", notice.Output, StringComparison.Ordinal);
        Assert.Contains("Ask before running it.", notice.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(id, (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InboundPolicy_DoesNotHoldMessages()
    {
        // The inbound default applies only to file writes.
        SetPolicy("gpu2", """{ "inbound": { "default": "review" } }""");

        string id = await SendAsync();

        await WaitForInboxAsync("gpu2", "codex", id);
        Assert.Empty(_cluster.Review.ListPending("bob"));
    }

    [Fact]
    public async Task Approve_WhileRecipientOffline_DeliversAfterRestart()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        string id = await SendAsync();
        await WaitForSentStateAsync("outbound_review");
        await _cluster.StopDaemonAsync("gpu2");

        await _cluster.Review.ApproveAsync("alice", SinglePending("alice").Id, TestContext.Current.CancellationToken);
        await WaitForSentStateAsync("routed");
        _cluster.StartDaemon("gpu2");

        await WaitForInboxAsync("gpu2", "codex", id);
    }
}
