using System.Text.Json;

using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Tests.Messages;

public sealed class MessageKindTextTests
{
    public static TheoryData<MessageKind> AllKinds => new(Enum.GetValues<MessageKind>());

    [Theory]
    [MemberData(nameof(AllKinds))]
    public void Format_MatchesJsonNameAndRoundTrips(MessageKind kind)
    {
        string text = MessageKindText.Format(kind);

        Assert.Equal($"\"{text}\"", JsonSerializer.Serialize(kind, ProtocolJsonContext.Default.MessageKind));
        Assert.Equal(kind, MessageKindText.TryParse(text));
    }

    [Fact]
    public void TryParse_UnknownName_ReturnsNull()
    {
        Assert.Null(MessageKindText.TryParse("Task"));
    }
}
