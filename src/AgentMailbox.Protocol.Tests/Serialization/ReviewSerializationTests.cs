using System.Text.Json;

using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Serialization;

public sealed class ReviewSerializationTests
{
    private const string ItemId = "01JF3ZABCDEFGHJKMNPQRSTVWX";
    private const string Password = "correct horse battery";

    [Fact]
    public void ReviewActionFrame_UsesTypeDiscriminatorAndSnakeCase()
    {
        Frame frame = new ReviewActionFrame("r1", "alice", Password, ItemId, ReviewAction.Reject, Comment: "no");

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);

        Assert.Equal($$"""{"type":"review.action","request_id":"r1","user":"alice","password":"{{Password}}","item_id":"{{ItemId}}","action":"reject","comment":"no"}""", json);
    }

    [Fact]
    public void ReviewResponseFrame_RoundTrip_PreservesEntries()
    {
        string id = MessageId.New();
        var message = new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Kind = MessageKind.Task,
            Subject = "s",
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
        Frame frame = new ReviewResponseFrame("r1", Entries: [new ReviewEntry(ItemId, ReviewStage.Inbound, "gpu2", message, DateTimeOffset.UnixEpoch)]);

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);
        ReviewResponseFrame back = Assert.IsType<ReviewResponseFrame>(JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));

        ReviewEntry entry = Assert.Single(back.Entries!);
        Assert.Equal((ItemId, ReviewStage.Inbound, "gpu2", id), (entry.ItemId, entry.Stage, entry.Machine, entry.Message.Id));
        Assert.Contains("\"stage\":\"inbound\"", json, StringComparison.Ordinal);
        Assert.Null(back.Error);
    }

    [Fact]
    public void ReviewListRequest_UsesLocalTypeName()
    {
        LocalRequest request = new ReviewListRequest("alice", Password);

        string json = JsonSerializer.Serialize(request, ProtocolJsonContext.Default.LocalRequest);

        Assert.Equal($$"""{"type":"review_list","user":"alice","password":"{{Password}}"}""", json);
    }

    public static TheoryData<object> PasswordCarriers() =>
    [
        new ReviewListFrame("r1", "alice", Password),
        new ReviewActionFrame("r1", "alice", Password, ItemId, ReviewAction.Approve, "s", "b"),
        new ReviewListRequest("alice", Password),
        new ReviewActionRequest("alice", Password, ItemId, ReviewAction.Reject, Comment: "c"),
    ];

    [Theory]
    [MemberData(nameof(PasswordCarriers))]
    public void ToString_OmitsPassword(object carrier)
    {
        string text = carrier.ToString()!;

        Assert.DoesNotContain(Password, text, StringComparison.Ordinal);
        Assert.Contains("alice", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ReviewStage.Outbound, "outbound")]
    [InlineData(ReviewStage.Inbound, "inbound")]
    public void ReviewStage_SerializesAsLowercaseName(ReviewStage stage, string name)
    {
        string json = JsonSerializer.Serialize(new ReviewEntry(ItemId, stage, "ws1", new MailMessage
        {
            Id = ItemId,
            Thread = ItemId,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Kind = MessageKind.Message,
            Subject = "s",
            CreatedAt = DateTimeOffset.UnixEpoch,
        }, DateTimeOffset.UnixEpoch), ProtocolJsonContext.Default.ReviewEntry);

        Assert.Contains($"\"stage\":\"{name}\"", json, StringComparison.Ordinal);
    }
}
