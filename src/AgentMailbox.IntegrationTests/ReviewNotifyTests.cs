using System.Collections.Concurrent;
using System.Text;

using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the <c>review.notify</c> frame, which reports to a daemon that review items of its machine are pending, see <c>docs/Design.md</c> section 7.3.
/// </summary>
public sealed class ReviewNotifyTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private readonly ConcurrentDictionary<string, ConcurrentQueue<int>> _notified = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync(reviewNotifyInterval: TimeSpan.FromMilliseconds(100));
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "alice"));
        Start("ws1");
        Start("gpu2");
        await WaitConnectedAsync("ws1");
        await WaitConnectedAsync("gpu2");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    [Fact]
    public async Task OutboundItems_NotifySenderMachineWithCount()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");

        await SendAsync();
        await WaitNotifiedAsync("ws1", [1]);
        await SendAsync();
        await WaitNotifiedAsync("ws1", [1, 2]);
        Assert.Empty(Notified("gpu2"));
    }

    [Fact]
    public async Task InboundItems_NotifyTargetMachine()
    {
        SetPolicy("gpu2", """{ "inbound": { "default": "review" } }""");

        LocalResponse held = await _cluster.FileAsync("ws1", "claude", "gpu2", new FileQuery("repo", "new.txt", FileOperation.Write, Content: Encoding.UTF8.GetBytes("x")));
        Assert.NotNull(Assert.IsType<FileResponse>(held).Result.PendingReview);
        await WaitNotifiedAsync("gpu2", [1]);
        Assert.Empty(Notified("ws1"));
    }

    [Fact]
    public async Task DecidedItems_DoNotNotifyAndNewItemNotifiesAgain()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        await SendAsync();
        await WaitNotifiedAsync("ws1", [1]);

        ReviewItem item = Assert.Single(_cluster.HubStore.PendingReviewItems("alice"));
        Assert.Equal(ReviewOutcome.Done, (await _cluster.Review.ApproveAsync("alice", item.Id, Token)).Outcome);
        await Task.Delay(500, Token);
        Assert.Equal([1], Notified("ws1"));

        await SendAsync();
        await WaitNotifiedAsync("ws1", [1, 1]);
    }

    [Fact]
    public async Task Reconnect_NotifiesPendingItemsAgain()
    {
        SetPolicy("ws1", """{ "outbound": { "default": "review" } }""");
        await SendAsync();
        await WaitNotifiedAsync("ws1", [1]);

        await _cluster.StopDaemonAsync("ws1");
        Start("ws1");
        await WaitNotifiedAsync("ws1", [1, 1]);
    }

    private void Start(string machine)
    {
        ConcurrentQueue<int> queue = _notified.GetOrAdd(machine, _ => new ConcurrentQueue<int>());
        // gpu2 accepts file writes from ws1, so that an inbound item can be held: messages pass no inbound review.
        IReadOnlyList<RootOptions>? roots = machine == "gpu2"
            ? [new RootOptions("repo", Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("gpu2"), "repo")).FullName, ["ws1"], ["ws1"], [])]
            : null;
        _cluster.StartDaemon(machine, roots).Host.Hub.ReviewPending += queue.Enqueue;
    }

    private int[] Notified(string machine) => [.. _notified[machine]];

    private void SetPolicy(string machine, string json) =>
        Assert.True(_cluster.HubStore.SetPolicy(machine, ReviewPolicy.Parse(json).ToJson()));

    private async Task SendAsync()
    {
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "s", "--body", "b");
        Assert.Equal(0, sent.ExitCode);
    }

    private Task WaitConnectedAsync(string machine) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machine, "claude", "status")).Output.Contains("connected: yes", StringComparison.Ordinal),
        $"{machine} connects");

    /// <summary>
    /// Waits until <paramref name="machine"/> has received exactly <paramref name="expected"/>, then checks that no further notification follows within five check intervals.
    /// </summary>
    private async Task WaitNotifiedAsync(string machine, int[] expected)
    {
        await TestCluster.WaitUntilAsync(
            () => Task.FromResult(Notified(machine).SequenceEqual(expected)),
            $"{machine} is notified of [{string.Join(", ", expected)}]");
        await Task.Delay(500, Token);
        Assert.Equal(expected, Notified(machine));
    }
}
