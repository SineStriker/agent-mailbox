using AgentMailbox.Cli.Commands;
using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests <c>mailbox review</c> end to end: CLI, daemon, hub and back.
/// </summary>
public sealed class ReviewCommandTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private readonly FakeTerminal _alice = new("password-a");

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");

        // alice owns ws1 and gpu2, bob owns gpu2.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "alice"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "bob"));
        Assert.True(_cluster.HubStore.SetPolicy("ws1", ReviewPolicy.Parse("""{ "outbound": { "default": "review" } }""").ToJson()));
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    /// <summary>
    /// Sends a message from claude@ws1 to codex@gpu2 and returns the identifier of its outbound review item.
    /// </summary>
    private async Task<(string MessageId, string ItemId)> SendHeldAsync(string subject = "Run the benchmark")
    {
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", subject, "--body", "Use the full dataset.");
        Assert.Equal(0, sent.ExitCode);
        string id = sent.FirstLine;
        await TestCluster.WaitUntilAsync(
            () => Task.FromResult(_cluster.Review.ListPending("alice").Any(item => item.Content.Id == id)),
            "the message is held for review");
        return (id, _cluster.Review.ListPending("alice").Single(item => item.Content.Id == id).Id);
    }

    private Task WaitForInboxAsync(string agent, string text) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(agent == "claude" ? "ws1" : "gpu2", agent, "inbox")).Output.Contains(text, StringComparison.Ordinal),
        $"the inbox of {agent} contains {text}");

    [Fact]
    public async Task List_ShowsPendingItemsOfThisMachine()
    {
        (_, string itemId) = await SendHeldAsync();

        CliResult list = await _cluster.ReviewAsync("ws1", _alice, "list", "--user", "alice");

        Assert.Equal(0, list.ExitCode);
        Assert.StartsWith($"{itemId} outbound", list.Output, StringComparison.Ordinal);
        Assert.Contains("claude@ws1 -> codex@gpu2  Run the benchmark", list.Output, StringComparison.Ordinal);
        Assert.Equal(1, _alice.Prompts);
    }

    [Fact]
    public async Task List_OnAnotherOwnedMachine_DoesNotShowTheItem()
    {
        (_, string itemId) = await SendHeldAsync();

        CliResult list = await _cluster.ReviewAsync("gpu2", _alice, "list", "--user", "alice");
        CliResult approve = await _cluster.ReviewAsync("gpu2", _alice, "approve", itemId, "--user", "alice");

        Assert.Equal("No pending review items.", list.FirstLine);
        Assert.Equal(1, approve.ExitCode);
        Assert.Contains("not_found", approve.Error, StringComparison.Ordinal);
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task Show_PrintsTheMessage()
    {
        (string id, string itemId) = await SendHeldAsync();

        CliResult show = await _cluster.ReviewAsync("ws1", _alice, "show", itemId, "--user", "alice");

        Assert.Equal(0, show.ExitCode);
        Assert.Contains("Review:   outbound on ws1", show.Output, StringComparison.Ordinal);
        Assert.Contains($"Id:       {id}", show.Output, StringComparison.Ordinal);
        Assert.Contains("Use the full dataset.", show.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approve_DeliversTheMessage()
    {
        (string id, string itemId) = await SendHeldAsync();

        CliResult approve = await _cluster.ReviewAsync("ws1", _alice, "approve", itemId, "--user", "alice");

        Assert.Equal(0, approve.ExitCode);
        Assert.Equal($"{itemId} approved", approve.FirstLine);
        await WaitForInboxAsync("codex", id);
    }

    [Fact]
    public async Task Approve_SeveralItems_AsksForThePasswordOnce()
    {
        (_, string first) = await SendHeldAsync("First");
        (string id, string second) = await SendHeldAsync("Second");

        CliResult approve = await _cluster.ReviewAsync("ws1", _alice, "approve", first, second, "--user", "alice");

        Assert.Equal(0, approve.ExitCode);
        Assert.Equal(1, _alice.Prompts);
        Assert.Empty(_cluster.Review.ListPending("alice"));
        await WaitForInboxAsync("codex", id);
    }

    [Fact]
    public async Task Approve_WithSubject_DeliversTheEditedMessage()
    {
        (_, string itemId) = await SendHeldAsync();

        CliResult approve = await _cluster.ReviewAsync("ws1", _alice, "approve", itemId, "--user", "alice", "--subject", "Run the small benchmark");

        Assert.Equal(0, approve.ExitCode);
        await WaitForInboxAsync("codex", "Run the small benchmark");
    }

    [Fact]
    public async Task Edit_AppliesTheEditorResult()
    {
        (string id, string itemId) = await SendHeldAsync();
        var terminal = new FakeTerminal("password-a", text => text
            .Replace("Subject: Run the benchmark", "Subject: Run half the benchmark", StringComparison.Ordinal)
            .Replace("full dataset.", "first half of the dataset.\n", StringComparison.Ordinal));

        CliResult edit = await _cluster.ReviewAsync("ws1", terminal, "edit", itemId, "--user", "alice");

        Assert.Equal(0, edit.ExitCode);
        await WaitForInboxAsync("codex", "Run half the benchmark");
        CliResult read = await _cluster.MailboxAsync("gpu2", "codex", "read", id);
        Assert.EndsWith("Use the first half of the dataset.", read.Output.TrimEnd('\r', '\n'), StringComparison.Ordinal);
        Assert.Equal(1, terminal.Prompts);
    }

    [Fact]
    public async Task Edit_Unchanged_DoesNotApprove()
    {
        (_, string itemId) = await SendHeldAsync();

        CliResult edit = await _cluster.ReviewAsync("ws1", new FakeTerminal("password-a", text => text), "edit", itemId, "--user", "alice");

        Assert.Equal(1, edit.ExitCode);
        Assert.Contains("unchanged", edit.Error, StringComparison.Ordinal);
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task Reject_SendsNoticeWithComment()
    {
        (string id, string itemId) = await SendHeldAsync();

        CliResult reject = await _cluster.ReviewAsync("ws1", _alice, "reject", itemId, "--user", "alice", "-m", "Too expensive.");

        Assert.Equal(0, reject.ExitCode);
        Assert.Equal($"{itemId} rejected", reject.FirstLine);
        await WaitForInboxAsync("claude", "Rejected: Run the benchmark");
        Assert.DoesNotContain(id, (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WrongPassword_IsRejectedAndKeepsItemPending()
    {
        (_, string itemId) = await SendHeldAsync();

        CliResult approve = await _cluster.ReviewAsync("ws1", new FakeTerminal("password-b"), "approve", itemId, "--user", "alice");

        Assert.Equal(1, approve.ExitCode);
        Assert.Contains("unauthorized", approve.Error, StringComparison.Ordinal);
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task NonOwner_SeesNothingAndCannotApprove()
    {
        (_, string itemId) = await SendHeldAsync();
        var bob = new FakeTerminal("password-b");

        CliResult list = await _cluster.ReviewAsync("ws1", bob, "list", "--user", "bob");
        CliResult approve = await _cluster.ReviewAsync("ws1", bob, "approve", itemId, "--user", "bob");

        Assert.Equal("No pending review items.", list.FirstLine);
        Assert.Equal(1, approve.ExitCode);
        Assert.Contains("not_found", approve.Error, StringComparison.Ordinal);
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task NoTerminal_RefusesWithoutContactingTheHub()
    {
        (_, string itemId) = await SendHeldAsync();
        var noTerminal = new FakeTerminal(null);

        CliResult approve = await _cluster.ReviewAsync("ws1", noTerminal, "approve", itemId, "--user", "alice");

        Assert.Equal(1, approve.ExitCode);
        Assert.Contains("not a terminal", approve.Error, StringComparison.Ordinal);
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task RepeatedWrongPasswords_LockTheUser()
    {
        (_, string itemId) = await SendHeldAsync();
        var wrong = new FakeTerminal("wrong-password");
        for (int i = 0; i < PasswordAuthenticator.MaxConsecutiveFailures; i++)
        {
            Assert.Contains("unauthorized", (await _cluster.ReviewAsync("ws1", wrong, "list", "--user", "alice")).Error, StringComparison.Ordinal);
        }

        CliResult approve = await _cluster.ReviewAsync("ws1", _alice, "approve", itemId, "--user", "alice");

        Assert.Equal(1, approve.ExitCode);
        Assert.Contains("rate_limited", approve.Error, StringComparison.Ordinal);
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject", "x", "--subject", "s")]
    [InlineData("approve", "a", "b", "--subject", "s")]
    [InlineData("list", "--comment", "c")]
    [InlineData("frobnicate")]
    public async Task InvalidUsage_ExitsWithoutPrompting(params string[] args)
    {
        var terminal = new FakeTerminal("password-a");

        CliResult result = await _cluster.ReviewAsync("ws1", terminal, args);

        Assert.Equal(2, result.ExitCode);
        Assert.Equal(0, terminal.Prompts);
    }

    [Theory]
    [InlineData("Subject: New\n\nBody", "Body", "New", "Body")]
    [InlineData("Subject: New\n\nBody\n", "Body", "New", "Body")]
    [InlineData("Subject: New\n\nBody\n", "Body\n", "New", "Body\n")]
    [InlineData("Subject:  Padded  \r\n\r\nLine 1\r\nLine 2", "x", "Padded", "Line 1\nLine 2")]
    [InlineData("Subject: Only", "x", "Only", "")]
    public void ParseEdit_AcceptsTheFormat(string text, string originalBody, string subject, string body)
    {
        Assert.Equal((subject, body), MailboxCommands.ParseEdit(text, originalBody));
    }

    [Theory]
    [InlineData("New\n\nBody")]
    [InlineData("Subject: New\nBody")]
    [InlineData("")]
    public void ParseEdit_RejectsOtherFormats(string text)
    {
        Assert.Null(MailboxCommands.ParseEdit(text, "Body"));
    }
}
