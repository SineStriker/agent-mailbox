using System.Text.Json;

using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Messages;

public sealed class DeliveryStatusTextTests
{
    public static TheoryData<DeliveryStatus> AllStatuses => new(Enum.GetValues<DeliveryStatus>());

    [Theory]
    [MemberData(nameof(AllStatuses))]
    public void Format_MatchesJsonNameAndRoundTrips(DeliveryStatus status)
    {
        string text = DeliveryStatusText.Format(status);

        Assert.Equal($"\"{text}\"", JsonSerializer.Serialize(status, ProtocolJsonContext.Default.DeliveryStatus));
        Assert.Equal(status, DeliveryStatusText.Parse(text));
    }

    [Fact]
    public void Parse_UnknownName_Throws()
    {
        Assert.Throws<FormatException>(() => DeliveryStatusText.Parse("pending"));
    }
}
