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

        Assert.True(_store.StoreIncoming(message, ["codex"]));
        Assert.False(_store.StoreIncoming(message, ["codex"]));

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
    public void Store_SurvivesReopen()
    {
        MailMessage message = Message();
        _store.QueueOutgoing(message);

        using var reopened = new DaemonStore(Path.Combine(_dir, "daemon.db"));

        Assert.Equal([message.Id], reopened.QueuedOutgoing().Select(m => m.Id));
    }
}
