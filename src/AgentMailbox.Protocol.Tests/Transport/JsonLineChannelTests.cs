using System.Text;

using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Protocol.Tests.Transport;

public sealed class JsonLineChannelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReadAsync_TwoLines_ReturnsBothValues()
    {
        var stream = new MemoryStream();
        var writer = new JsonLineChannel(stream);
        await writer.WriteAsync<LocalRequest>(new StatusRequest(), ProtocolJsonContext.Default.LocalRequest, Token);
        await writer.WriteAsync<LocalRequest>(new InboxRequest("codex", IncludeRead: true), ProtocolJsonContext.Default.LocalRequest, Token);
        stream.Position = 0;

        var reader = new JsonLineChannel(stream);
        LocalRequest? first = await reader.ReadAsync(ProtocolJsonContext.Default.LocalRequest, Token);
        LocalRequest? second = await reader.ReadAsync(ProtocolJsonContext.Default.LocalRequest, Token);
        LocalRequest? end = await reader.ReadAsync(ProtocolJsonContext.Default.LocalRequest, Token);

        Assert.IsType<StatusRequest>(first);
        Assert.Equal(new InboxRequest("codex", true), second);
        Assert.Null(end);
    }

    [Fact]
    public async Task WriteAsync_BodyWithLineFeeds_StaysOnOneLine()
    {
        var stream = new MemoryStream();
        await new JsonLineChannel(stream).WriteAsync<LocalRequest>(
            new SendRequest("claude", ["codex@gpu2"], [], AgentMailbox.Protocol.Messages.MessageKind.Message, "s", "line 1\nline 2"),
            ProtocolJsonContext.Default.LocalRequest,
            Token);

        string text = Encoding.UTF8.GetString(stream.ToArray());

        Assert.Equal(1, text.Count(c => c == '\n'));
        Assert.EndsWith("\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadAsync_StreamEndsInsideLine_Throws()
    {
        var reader = new JsonLineChannel(new MemoryStream("{\"type\":\"status\""u8.ToArray()));

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(ProtocolJsonContext.Default.LocalRequest, Token));
    }

    [Fact]
    public async Task ReadAsync_LineExceedsLimit_Throws()
    {
        var reader = new JsonLineChannel(new MemoryStream(new byte[ProtocolConstants.MaxFrameBytes + 1]));

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(ProtocolJsonContext.Default.LocalRequest, Token));
    }

    [Fact]
    public async Task ReadAsync_InvalidJson_Throws()
    {
        var reader = new JsonLineChannel(new MemoryStream("not json\n"u8.ToArray()));

        await Assert.ThrowsAsync<InvalidDataException>(() => reader.ReadAsync(ProtocolJsonContext.Default.LocalRequest, Token));
    }
}
