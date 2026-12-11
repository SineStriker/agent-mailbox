using AgentMailbox.Daemon.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Daemon.Tests.Storage;

public sealed class DaemonStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-store-").FullName;
    private readonly DaemonStore _store;

    public DaemonStoreTests()
    {
        _store = new DaemonStore(Path.Combine(_dir, "daemon.db"));
    }

    public void Dispose()
    {
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static MailMessage Message(string from = "claude@ws1", string to = "codex@gpu2")
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse(from),
            To = [AgentAddress.Parse(to)],
            Subject = "subject",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    [Fact]
    public void QueueOutgoing_StaysQueuedUntilSubmitted()
    {
        MailMessage message = Message();

        _store.QueueOutgoing(message);
        Assert.Equal([message.Id], _store.QueuedOutgoing().Select(m => m.Id));
        Assert.Equal(1, _store.QueuedCount());

        _store.MarkSubmitted(message.Id);
        Assert.Empty(_store.QueuedOutgoing());
        SentEntry sent = Assert.Single(_store.Sent("claude", 10));
        Assert.Equal(DeliveryStatus.Submitted, sent.Status);
        Assert.Equal(DeliveryStatus.Submitted, Assert.Single(sent.Recipients).Status);
    }

    [Fact]
    public void MarkFailed_RecordsError()
    {
        MailMessage message = Message();
        _store.QueueOutgoing(message);

        _store.MarkFailed(message.Id, "unknown_machine: gpu2");

        SentEntry sent = Assert.Single(_store.Sent("claude", 10));
        Assert.Equal(DeliveryStatus.Failed, sent.Status);
        Assert.Equal("unknown_machine: gpu2", sent.Error);
        Assert.Empty(_store.QueuedOutgoing());
    }

    [Fact]
    public void UpdateReceipt_ChangesRecipientState()
    {
        MailMessage message = Message();
        _store.QueueOutgoing(message);
        _store.MarkSubmitted(message.Id);

        _store.UpdateReceipt(message.Id, AgentAddress.Parse("codex@gpu2"), DeliveryStatus.Read);

        Assert.Equal(DeliveryStatus.Read, Assert.Single(Assert.Single(_store.Sent("claude", 10)).Recipients).Status);
    }

    [Fact]
    public void StoreIncoming_RepeatedDelivery_IsIdempotent()
    {
        MailMessage message = Message();

        Assert.Equal(["codex"], _store.StoreIncoming(message, ["codex"]));
        Assert.Empty(_store.StoreIncoming(message, ["codex"]));

        Assert.Single(_store.Inbox("codex", includeRead: true));
    }

    [Fact]
    public void Read_MarksOnceAndHidesFromUnreadInbox()
    {
        MailMessage message = Message();
        _store.StoreIncoming(message, ["codex"]);

        var first = _store.Read("codex", message.Id);
        var second = _store.Read("codex", message.Id);

        Assert.True(first?.NewlyRead);
        Assert.False(second?.NewlyRead);
        Assert.Empty(_store.Inbox("codex", includeRead: false));
        Assert.True(Assert.Single(_store.Inbox("codex", includeRead: true)).Read);
        Assert.Equal([(message.Id, "codex")], _store.UnreportedReads());

        _store.MarkReadReported(message.Id, "codex");
        Assert.Empty(_store.UnreportedReads());
    }

    [Fact]
    public void Read_OtherAgentsMessage_ReturnsNull()
    {
        MailMessage message = Message();
        _store.StoreIncoming(message, ["codex"]);

        Assert.Null(_store.Read("dsh", message.Id));
    }

    [Fact]
    public void Read_OwnSentMessage_ReturnsMessageWithoutMarking()
    {
        MailMessage message = Message();
        _store.QueueOutgoing(message);

        var result = _store.Read("claude", message.Id);

        Assert.Equal(message.Id, result?.Message.Id);
        Assert.False(result?.NewlyRead);
    }

    [Fact]
    public void FindThread_ReturnsStoredThread()
    {
        MailMessage message = Message() with { Thread = MessageId.New() };
        _store.StoreIncoming(message, ["codex"]);

        Assert.Equal(message.Thread, _store.FindThread(message.Id));
        Assert.Null(_store.FindThread(MessageId.New()));
    }

    [Fact]
    public void Export_FollowsOutgoingAndIncomingState()
    {
        string dataDir = Path.Combine(_dir, "data");
        var export = new MessageFileExport(dataDir, DaemonLog.Null);
        using var store = new DaemonStore(Path.Combine(_dir, "export.db"), export);
        MailMessage sent = Message();
        MailMessage failed = Message();
        MailMessage received = Message(from: "codex@gpu2", to: "claude@ws1");

        store.QueueOutgoing(sent);
        store.QueueOutgoing(failed);
        Assert.True(File.Exists(export.OutgoingPath(OutgoingFolder.Queued, sent.Id)));

        store.MarkSubmitted(sent.Id);
        store.MarkFailed(failed.Id, "unknown_machine: gpu9");
        store.StoreIncoming(received, ["claude", "dsh"]);

        Assert.Equal(
            [
                Path.Combine("inbox", "claude", received.Id + ".md"),
                Path.Combine("inbox", "dsh", received.Id + ".md"),
                Path.Combine("rejected", failed.Id + ".md"),
                Path.Combine("sent", sent.Id + ".md"),
            ],
            Directory.GetFiles(dataDir, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dataDir, f)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ExportMissing_RestoresDeletedFiles()
    {
        string dataDir = Path.Combine(_dir, "data");
        var export = new MessageFileExport(dataDir, DaemonLog.Null);
        using var store = new DaemonStore(Path.Combine(_dir, "export.db"), export);
        MailMessage queued = Message();
        MailMessage received = Message(from: "codex@gpu2", to: "claude@ws1");
        store.QueueOutgoing(queued);
        store.StoreIncoming(received, ["claude"]);
        Directory.Delete(dataDir, recursive: true);

        store.ExportMissing();

        Assert.True(File.Exists(export.OutgoingPath(OutgoingFolder.Queued, queued.Id)));
        Assert.True(File.Exists(export.InboxPath("claude", received.Id)));
    }

    [Fact]
    public void Store_SurvivesReopen()
    {
        MailMessage message = Message();
        _store.QueueOutgoing(message);

        using var reopened = new DaemonStore(Path.Combine(_dir, "daemon.db"));

        Assert.Equal([message.Id], reopened.QueuedOutgoing().Select(m => m.Id));
    }

    [Fact]
    public void Thread_StopsBeforeBodyLimit_AndKeepsNewest()
    {
        string thread = MessageId.New();
        var ids = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            MailMessage message = Message() with { Thread = thread, Body = new string('x', 1024 * 1024) };
            _store.StoreIncoming(message, ["codex"]);
            ids.Add(message.Id);
        }

        (IReadOnlyList<ThreadEntry> messages, int omitted, IReadOnlyList<string> newlyRead) = _store.Thread("codex", thread, 500);

        Assert.Equal(ids[1..], messages.Select(m => m.Message.Id));
        Assert.Equal(1, omitted);
        Assert.Equal(3, newlyRead.Count);
        Assert.Empty(_store.Thread("claude", thread, 500).Messages);
    }

    [Fact]
    public void Thread_ReturnsNewestMessage_EvenIfLargerThanLimit()
    {
        string thread = MessageId.New();
        MailMessage message = Message() with { Thread = thread, Body = new string('x', DaemonStore.MaxThreadBodyBytes + 1) };
        _store.StoreIncoming(message, ["codex"]);

        Assert.Single(_store.Thread("codex", thread, 500).Messages);
    }
}
