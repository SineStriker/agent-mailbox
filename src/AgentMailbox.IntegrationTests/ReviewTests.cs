using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.IntegrationTests;

public sealed class ReviewTests : IAsyncLifetime
{
    private const string ReviewAll = """{ "outbound": { "default": "review" }, "inbound": { "default": "review" } }""";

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
        ReviewResult result = await _cluster.Review.ApproveAsync("alice", item.Id, null, TestContext.Current.CancellationToken);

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
        ReviewResult result = await _cluster.Review.ApproveAsync("bob", itemId, null, TestContext.Current.CancellationToken);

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
    public async Task BothStages_EditsApplyInOrder()
    {
        SetPolicy("ws1", ReviewAll);
        SetPolicy("gpu2", ReviewAll);
        string id = await SendAsync(body: "draft");
        await WaitForSentStateAsync("outbound_review");

        await _cluster.Review.ApproveAsync("alice", SinglePending("alice").Id, new MessageEdit(null, "outbound edit"), TestContext.Current.CancellationToken);
        await WaitForSentStateAsync("inbound_review");
        ReviewItem inbound = SinglePending("bob");
        Assert.Equal((ReviewStage.Inbound, "outbound edit"), (inbound.Stage, inbound.Content.Body));
        await _cluster.Review.ApproveAsync("bob", inbound.Id, new MessageEdit("Run a small benchmark", "inbound edit"), TestContext.Current.CancellationToken);

        await WaitForInboxAsync("gpu2", "codex", id);
        CliResult read = await _cluster.MailboxAsync("gpu2", "codex", "read", id);
        Assert.Contains("Subject:  Run a small benchmark", read.Output, StringComparison.Ordinal);
        Assert.Contains("inbound edit", read.Output, StringComparison.Ordinal);
        Assert.DoesNotContain("draft", read.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InboundReview_RuleMatchesOnlyTasksFromWs1()
    {
        SetPolicy("gpu2", """{ "inbound": { "rules": [ { "match": { "kind": "task", "from_machine": "ws1" }, "policy": "review" } ] } }""");

        string question = (await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--kind", "question", "--subject", "Which GPU?")).FirstLine;
        string task = await SendAsync();

        await WaitForInboxAsync("gpu2", "codex", question);
        await WaitForSentStateAsync("inbound_review");
        Assert.Equal(task, SinglePending("bob").Content.Id);
        Assert.DoesNotContain(task, (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approve_WhileRecipientOffline_DeliversAfterRestart()
    {
        SetPolicy("gpu2", """{ "inbound": { "default": "review" } }""");
        string id = await SendAsync();
        await WaitForSentStateAsync("inbound_review");
        await _cluster.StopDaemonAsync("gpu2");

        await _cluster.Review.ApproveAsync("bob", SinglePending("bob").Id, null, TestContext.Current.CancellationToken);
        await WaitForSentStateAsync("routed");
        _cluster.StartDaemon("gpu2");

        await WaitForInboxAsync("gpu2", "codex", id);
    }

    [Fact]
    public async Task Approve_InvalidEdit_IsRefusedAndKeepsItemPending()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        await SendAsync();
        await WaitForSentStateAsync("outbound_review");
        string itemId = SinglePending("alice").Id;

        ReviewResult result = await _cluster.Review.ApproveAsync("alice", itemId, new MessageEdit("two\nlines", null), TestContext.Current.CancellationToken);

        Assert.Equal(ReviewOutcome.Invalid, result.Outcome);
        Assert.Equal(itemId, SinglePending("alice").Id);
    }
}
