using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

public sealed class HubStoreTests : IDisposable
{
    private static readonly HashSet<string> None = [];

    private readonly string _dir = Directory.CreateTempSubdirectory("amb-hubstore-").FullName;
    private readonly HubStore _store;

    public HubStoreTests()
    {
        _store = new HubStore(DatabasePath);
        foreach (string machine in new[] { "ws1", "gpu2", "lab3" })
        {
            Assert.True(_store.AddMachine(machine, "hash-" + machine));
        }

        // alice owns ws1, bob owns gpu2 and lab3.
        Assert.True(_store.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_store.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Assert.True(_store.AddOwner("ws1", "alice"));
        Assert.True(_store.AddOwner("gpu2", "bob"));
        Assert.True(_store.AddOwner("lab3", "bob"));
    }

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static MailMessage Message(params string[] to)
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = (to.Length == 0 ? ["codex@gpu2"] : to).Select(AgentAddress.Parse).ToList(),
            Subject = "subject",
            Body = "original body",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private static MailMessage Notice(MailMessage original) =>
        RejectionNotice.Create(original, ReviewStage.Outbound, "ws1", "alice", "no", DateTimeOffset.UtcNow);

    private Dictionary<string, DeliveryStatus> States(string senderMachine = "ws1") =>
        _store.PendingReceipts(senderMachine).ToDictionary(r => r.Recipient.ToString(), r => r.Status);

    [Fact]
    public void InsertMessage_WithoutReview_RoutesCopy()
    {
        MailMessage message = Message();

        Assert.Equal(InsertOutcome.Inserted, _store.InsertMessage(message, outboundReview: false, None));

        Assert.Equal(DeliveryStatus.Routed, States()["codex@gpu2"]);
        Assert.Equal([message.Id], _store.PendingDeliveries("gpu2").Select(m => m.Id));
        Assert.Empty(_store.ReviewItemsOfMessage(message.Id));
    }

    [Fact]
    public void InsertMessage_OutboundReview_HoldsMessage()
    {
        MailMessage message = Message();

        _store.InsertMessage(message, outboundReview: true, None);

        Assert.Equal(DeliveryStatus.OutboundReview, States()["codex@gpu2"]);
        Assert.Empty(_store.PendingDeliveries("gpu2"));
        ReviewItem item = Assert.Single(_store.PendingReviewItems("alice"));
        Assert.Equal((ReviewStage.Outbound, "ws1", message.Id), (item.Stage, item.Machine, item.Content.Id));
        Assert.Empty(_store.PendingReviewItems("bob"));
    }

    [Fact]
    public void ApproveReviewItem_NonOwner_ReturnsNotFoundAndChangesNothing()
    {
        MailMessage message = Message();
        _store.InsertMessage(message, outboundReview: true, None);
        string itemId = Assert.Single(_store.PendingReviewItems("alice")).Id;

        Assert.Null(_store.FindReviewItem(itemId, "bob"));
        Assert.Equal(ReviewOutcome.NotFound, _store.ApproveReviewItem(itemId, "bob", null, None));
        Assert.Equal(ReviewOutcome.NotFound, _store.RejectReviewItem(itemId, "bob", "", Notice(message)));
        Assert.Equal(ReviewOutcome.NotFound, _store.ApproveReviewItem(itemId, "nobody", null, None));

        Assert.Equal(DeliveryStatus.OutboundReview, States()["codex@gpu2"]);
        Assert.Empty(_store.PendingDeliveries("gpu2"));
        Assert.Empty(_store.PendingDeliveries("ws1"));
    }

    [Fact]
    public void ApproveReviewItem_Owner_RoutesOnceAndRefusesSecondDecision()
    {
        MailMessage message = Message();
        _store.InsertMessage(message, outboundReview: true, None);
        string itemId = Assert.Single(_store.PendingReviewItems("alice")).Id;

        Assert.Equal(ReviewOutcome.Done, _store.ApproveReviewItem(itemId, "alice", null, None));
        Assert.Equal(ReviewOutcome.AlreadyDecided, _store.ApproveReviewItem(itemId, "alice", null, None));
        Assert.Equal(ReviewOutcome.AlreadyDecided, _store.RejectReviewItem(itemId, "alice", "", Notice(message)));

        Assert.Equal(DeliveryStatus.Routed, States()["codex@gpu2"]);
        Assert.Equal("original body", Assert.Single(_store.PendingDeliveries("gpu2")).Body);
        ReviewItem item = Assert.Single(_store.ReviewItemsOfMessage(message.Id));
        Assert.Equal((ReviewItem.Approved, "alice"), (item.Status, item.DecidedBy));
        Assert.Empty(_store.PendingReviewItems("alice"));
    }

    [Fact]
    public void ApproveReviewItem_Edited_DeliversEditAndKeepsSubmittedForm()
    {
        MailMessage message = Message();
        _store.InsertMessage(message, outboundReview: true, None);
        string itemId = Assert.Single(_store.PendingReviewItems("alice")).Id;

        _store.ApproveReviewItem(itemId, "alice", message with { Body = "edited body" }, None);

        Assert.Equal("edited body", Assert.Single(_store.PendingDeliveries("gpu2")).Body);
        Assert.Equal("edited body", Assert.Single(_store.ReviewItemsOfMessage(message.Id)).Edited?.Body);

        // The daemon resubmits the original after a lost acknowledgement. It must not count as a conflict.
        Assert.Equal(InsertOutcome.AlreadyStored, _store.InsertMessage(message, outboundReview: true, None));
    }

    [Fact]
    public void ApproveOutbound_ThenInboundReview_HoldsOnlyReviewedMachine()
    {
        MailMessage message = Message("codex@gpu2", "dsh@lab3");
        _store.InsertMessage(message, outboundReview: true, None);
        string outbound = Assert.Single(_store.PendingReviewItems("alice")).Id;

        _store.ApproveReviewItem(outbound, "alice", message with { Body = "outbound edit" }, new HashSet<string> { "gpu2" });

        Dictionary<string, DeliveryStatus> states = States();
        Assert.Equal(DeliveryStatus.InboundReview, states["codex@gpu2"]);
        Assert.Equal(DeliveryStatus.Routed, states["dsh@lab3"]);
        Assert.Equal("outbound edit", Assert.Single(_store.PendingDeliveries("lab3")).Body);
        ReviewItem inbound = Assert.Single(_store.PendingReviewItems("bob"));
        Assert.Equal((ReviewStage.Inbound, "gpu2", "outbound edit"), (inbound.Stage, inbound.Machine, inbound.Content.Body));
    }

    [Fact]
    public void ApproveInbound_Edited_ChangesOnlyThatMachine()
    {
        MailMessage message = Message("codex@gpu2", "dsh@lab3");
        _store.InsertMessage(message, outboundReview: false, new HashSet<string> { "gpu2" });
        string itemId = Assert.Single(_store.PendingReviewItems("bob")).Id;

        _store.ApproveReviewItem(itemId, "bob", message with { Body = "inbound edit" }, None);

        Assert.Equal("inbound edit", Assert.Single(_store.PendingDeliveries("gpu2")).Body);
        Assert.Equal("original body", Assert.Single(_store.PendingDeliveries("lab3")).Body);
        Assert.Equal(DeliveryStatus.Routed, States()["codex@gpu2"]);
    }

    [Fact]
    public void RejectInbound_RejectsOnlyThatMachineAndRoutesNotice()
    {
        MailMessage message = Message("codex@gpu2", "dsh@lab3");
        _store.InsertMessage(message, outboundReview: false, new HashSet<string> { "gpu2" });
        string itemId = Assert.Single(_store.PendingReviewItems("bob")).Id;
        MailMessage notice = Notice(message);

        Assert.Equal(ReviewOutcome.Done, _store.RejectReviewItem(itemId, "bob", "not here", notice));

        Dictionary<string, DeliveryStatus> states = States();
        Assert.Equal(DeliveryStatus.Rejected, states["codex@gpu2"]);
        Assert.Equal(DeliveryStatus.Routed, states["dsh@lab3"]);
        Assert.Empty(_store.PendingDeliveries("gpu2"));
        Assert.Equal([notice.Id], _store.PendingDeliveries("ws1").Select(m => m.Id));
        Assert.Equal("ws1", Assert.Single(_store.RoutedCopies(notice.Id)).Machine);
        ReviewItem item = Assert.Single(_store.ReviewItemsOfMessage(message.Id));
        Assert.Equal((ReviewItem.Rejected, "bob", "not here"), (item.Status, item.DecidedBy, item.Comment));
    }

    [Fact]
    public void RejectOutbound_RejectsEveryRecipient()
    {
        MailMessage message = Message("codex@gpu2", "dsh@lab3");
        _store.InsertMessage(message, outboundReview: true, None);
        string itemId = Assert.Single(_store.PendingReviewItems("alice")).Id;

        _store.RejectReviewItem(itemId, "alice", "", Notice(message));

        Assert.All(States().Values, status => Assert.Equal(DeliveryStatus.Rejected, status));
        Assert.Empty(_store.PendingDeliveries("gpu2"));
        Assert.Empty(_store.PendingDeliveries("lab3"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MarkRead_MessageUnderReview_ChangesNothing(bool outboundReview)
    {
        MailMessage message = Message();
        _store.InsertMessage(message, outboundReview, outboundReview ? None : new HashSet<string> { "gpu2" });

        Assert.False(_store.MarkRead(message.Id, AgentAddress.Parse("codex@gpu2")));
        Assert.Empty(_store.MarkDelivered(message.Id, "gpu2"));

        DeliveryStatus expected = outboundReview ? DeliveryStatus.OutboundReview : DeliveryStatus.InboundReview;
        Assert.Equal(expected, States()["codex@gpu2"]);
    }

    [Fact]
    public void MarkRead_RejectedMessage_ChangesNothing()
    {
        MailMessage message = Message();
        _store.InsertMessage(message, outboundReview: true, None);
        _store.RejectReviewItem(Assert.Single(_store.PendingReviewItems("alice")).Id, "alice", "", Notice(message));

        Assert.False(_store.MarkRead(message.Id, AgentAddress.Parse("codex@gpu2")));
    }

    [Fact]
    public void Open_DatabaseOfMilestoneOne_RoutesUndeliveredMessages()
    {
        MailMessage message = Message();
        _store.InsertMessage(message, outboundReview: false, None);
        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE recipients SET status = 'submitted'; DELETE FROM copies;";
            command.ExecuteNonQuery();
        }

        using var reopened = new HubStore(DatabasePath);

        Assert.Equal([message.Id], reopened.PendingDeliveries("gpu2").Select(m => m.Id));
    }

    [Fact]
    public void AddOwner_UnknownMachineOrUser_ReturnsFalse()
    {
        Assert.False(_store.AddOwner("nowhere", "alice"));
        Assert.False(_store.AddOwner("ws1", "nobody"));
        Assert.False(_store.AddOwner("ws1", "alice"));
    }

    [Fact]
    public void RemoveUser_RemovesOwnerships()
    {
        Assert.True(_store.RemoveUser("bob"));

        Assert.Equal([("ws1", "alice")], _store.ListOwners());
        Assert.Null(_store.FindPasswordHash("bob"));
    }

    [Fact]
    public void SetPolicy_UnknownMachine_ReturnsFalse()
    {
        Assert.False(_store.SetPolicy("nowhere", "{}"));
        Assert.True(_store.SetPolicy("ws1", "{}"));
        Assert.True(_store.SetPolicy("ws1", "{ }"));
        Assert.Equal("{ }", _store.GetPolicy("ws1"));
    }

    private string HoldFileWrite(string status = StoredFileWrite.InboundReview)
    {
        string id = MessageId.New();
        var write = new StoredFileWrite(id, "ws1", "claude", "gpu2",
            new Protocol.Files.FileQuery("repo", "a.txt", Protocol.Files.FileOperation.Write, Content: [1]), status);
        MailMessage display = Message() with { Id = id, Thread = id };
        _store.AddFileWrite(write, display, status == StoredFileWrite.OutboundReview ? ReviewStage.Outbound : ReviewStage.Inbound,
            status == StoredFileWrite.OutboundReview ? "ws1" : "gpu2");
        return id;
    }

    [Fact]
    public void ApproveFileItem_NonOwner_ReturnsNotFoundAndChangesNothing()
    {
        string writeId = HoldFileWrite();
        ReviewItem item = Assert.Single(_store.PendingReviewItems("bob"));
        Assert.Equal(writeId, item.WriteId);
        Assert.Empty(_store.PendingReviewItems("alice"));

        Assert.Equal((ReviewOutcome.NotFound, (string?)null), _store.ApproveFileItem(item.Id, "alice", inboundReview: false));
        Assert.Equal(ReviewOutcome.NotFound, _store.RejectFileItem(item.Id, "alice", "no", Notice(Message())));
        Assert.Equal(StoredFileWrite.InboundReview, _store.GetFileWrite(writeId)!.Status);

        Assert.Equal((ReviewOutcome.Done, writeId), _store.ApproveFileItem(item.Id, "bob", inboundReview: false));
        Assert.Equal((ReviewOutcome.AlreadyDecided, (string?)null), _store.ApproveFileItem(item.Id, "bob", inboundReview: false));
        Assert.True(_store.ClaimFileWrite(writeId));
        Assert.False(_store.ClaimFileWrite(writeId));
    }

    [Fact]
    public void ApproveOutboundFileItem_WithInboundReview_CreatesInboundItem()
    {
        string writeId = HoldFileWrite(StoredFileWrite.OutboundReview);
        ReviewItem outbound = Assert.Single(_store.PendingReviewItems("alice"));
        Assert.Equal((ReviewOutcome.Done, (string?)null), _store.ApproveFileItem(outbound.Id, "alice", inboundReview: true));
        ReviewItem inbound = Assert.Single(_store.PendingReviewItems("bob"));
        Assert.Equal((ReviewStage.Inbound, writeId), (inbound.Stage, inbound.WriteId));
        Assert.False(_store.ClaimFileWrite(writeId));
    }

    [Fact]
    public void Open_FileWriteLeftExecuting_ReturnsToApproved()
    {
        string writeId = HoldFileWrite();
        _store.ApproveFileItem(Assert.Single(_store.PendingReviewItems("bob")).Id, "bob", inboundReview: false);
        Assert.True(_store.ClaimFileWrite(writeId));
        _store.Dispose();

        using var reopened = new HubStore(DatabasePath);
        Assert.Equal(StoredFileWrite.Approved, reopened.GetFileWrite(writeId)!.Status);
    }
}

