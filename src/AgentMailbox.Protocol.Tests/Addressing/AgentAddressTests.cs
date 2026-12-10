using System.Text.Json;

using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Addressing;

public sealed class AgentAddressTests
{
    [Fact]
    public void TryParse_WellFormed_ReturnsParts()
    {
        AgentAddress? address = AgentAddress.TryParse("claude@ws1");

        Assert.NotNull(address);
        Assert.Equal("claude", address.Value.Agent);
        Assert.Equal("ws1", address.Value.Machine);
        Assert.Equal("claude@ws1", address.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("claude")]
    [InlineData("@ws1")]
    [InlineData("claude@")]
    [InlineData("a@b@c")]
    [InlineData("Claude@ws1")]
    [InlineData("claude@ws1/../x")]
    [InlineData("-claude@ws1")]
    [InlineData("claude @ws1")]
    public void TryParse_Malformed_ReturnsNull(string? text)
    {
        Assert.Null(AgentAddress.TryParse(text));
    }

    [Fact]
    public void Constructor_InvalidMachine_Throws()
    {
        Assert.Throws<ArgumentException>(() => new AgentAddress("claude", "WS1"));
    }

    [Fact]
    public void Json_RoundTrip_UsesStringForm()
    {
        var message = new MailMessage
        {
            Id = MessageId.New(),
            Thread = MessageId.New(),
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Subject = "s",
            CreatedAt = DateTimeOffset.UnixEpoch,
        };

        string json = JsonSerializer.Serialize(message, ProtocolJsonContext.Default.MailMessage);
        MailMessage? back = JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.MailMessage);

        Assert.Contains("\"from\":\"claude@ws1\"", json, StringComparison.Ordinal);
        Assert.Equal(message.From, back?.From);
    }

    [Fact]
    public void Json_MalformedAddress_Throws()
    {
        string json = $$"""{"id":"{{MessageId.New()}}","thread":"{{MessageId.New()}}","from":"bad","to":["codex@gpu2"],"subject":"s","created_at":"2026-01-01T00:00:00Z"}""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.MailMessage));
    }
}
