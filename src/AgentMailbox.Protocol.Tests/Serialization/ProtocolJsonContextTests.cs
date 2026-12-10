using System.Text.Json;

using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Serialization;

public sealed class ProtocolJsonContextTests
{
    [Fact]
    public void Frame_UsesTypeDiscriminatorAndSnakeCase()
    {
        Frame frame = new MessageAckFrame("01JF3ZABCDEFGHJKMNPQRSTVWX", DeliveryStatus.Read, "codex");

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);

        Assert.Equal("""{"type":"msg.ack","message_id":"01JF3ZABCDEFGHJKMNPQRSTVWX","status":"read","agent":"codex"}""", json);
    }

    [Fact]
    public void Frame_RoundTrip_PreservesDerivedType()
    {
        string id = MessageId.New();
        Frame frame = new MessageDeliverFrame(new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Kind = MessageKind.Task,
            Subject = "s",
            CreatedAt = DateTimeOffset.UnixEpoch,
        });

        string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);
        Frame? back = JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame);

        MessageDeliverFrame deliver = Assert.IsType<MessageDeliverFrame>(back);
        Assert.Equal(MessageKind.Task, deliver.Message.Kind);
        Assert.Contains("\"kind\":\"task\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"type":"exec","command":"rm -rf /"}""")]
    [InlineData("""{"message_id":"x"}""")]
    public void Frame_UnknownOrMissingType_Throws(string json)
    {
        Assert.ThrowsAny<Exception>(() => JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));
    }

    [Fact]
    public void Frame_MissingRequiredProperty_Throws()
    {
        Assert.Throws<JsonException>(() =>
            JsonSerializer.Deserialize("""{"type":"msg.submitted"}""", ProtocolJsonContext.Default.Frame));
    }

    [Fact]
    public void LocalResponse_NullOptionalValues_RoundTrip()
    {
        // Null values are omitted on output and must not be required on input.
        LocalResponse response = new SentResponse(
        [
            new SentEntry(MessageId.New(), "s", DateTimeOffset.UnixEpoch, DeliveryStatus.Submitted,
                [new RecipientStatus(AgentAddress.Parse("codex@gpu2"), DeliveryStatus.Read)]),
        ]);

        string json = JsonSerializer.Serialize(response, ProtocolJsonContext.Default.LocalResponse);
        LocalResponse? back = JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.LocalResponse);

        SentEntry entry = Assert.Single(Assert.IsType<SentResponse>(back).Entries);
        Assert.Null(entry.Error);
        Assert.DoesNotContain("error", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Frame_NullOptionalValues_RoundTrip()
    {
        Frame[] frames =
        [
            new ErrorFrame(ErrorCodes.Internal, "detail"),
            new MessageAckFrame(MessageId.New(), DeliveryStatus.Delivered),
        ];

        foreach (Frame frame in frames)
        {
            string json = JsonSerializer.Serialize(frame, ProtocolJsonContext.Default.Frame);
            Assert.Equal(frame, JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.Frame));
        }
    }

    [Fact]
    public void LocalRequest_RoundTrip_PreservesDerivedType()
    {
        LocalRequest request = new SendRequest("claude", ["codex@gpu2"], [], MessageKind.Question, "s", "b");

        string json = JsonSerializer.Serialize(request, ProtocolJsonContext.Default.LocalRequest);
        LocalRequest? back = JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.LocalRequest);

        SendRequest send = Assert.IsType<SendRequest>(back);
        Assert.Equal(MessageKind.Question, send.Kind);
        Assert.Equal(["codex@gpu2"], send.To);
    }
}
