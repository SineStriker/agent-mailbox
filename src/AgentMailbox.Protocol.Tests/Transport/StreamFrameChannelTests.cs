using System.IO.Pipes;
using System.Text;

using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Protocol.Tests.Transport;

public sealed class StreamFrameChannelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Frames_RoundTripAsLines()
    {
        var output = new MemoryStream();
        await using (var writer = new StreamFrameChannel(Stream.Null, output))
        {
            await writer.SendAsync(new HelloFrame("ws1", ProtocolConstants.ProtocolVersion), Token);
            await writer.SendAsync(new ErrorFrame("x", "line 1\nline 2"), Token);
            Assert.Equal(2, Encoding.UTF8.GetString(output.ToArray()).Count(c => c == '\n'));
        }

        await using var reader = new StreamFrameChannel(new MemoryStream(output.ToArray()), Stream.Null);
        Assert.Equal(new HelloFrame("ws1", ProtocolConstants.ProtocolVersion), await reader.ReceiveAsync(Token));
        Assert.Equal("line 1\nline 2", Assert.IsType<ErrorFrame>(await reader.ReceiveAsync(Token)).Detail);
        Assert.Null(await reader.ReceiveAsync(Token));
    }

    [Fact]
    public async Task ReceiveAsync_OversizedOrInvalidFrame_Throws()
    {
        await using var oversized = new StreamFrameChannel(new MemoryStream(new byte[ProtocolConstants.MaxFrameBytes + 1]), Stream.Null);
        await Assert.ThrowsAsync<InvalidDataException>(() => oversized.ReceiveAsync(Token));

        await using var invalid = new StreamFrameChannel(new MemoryStream("{\"type\":\"no_such_frame\"}\n"u8.ToArray()), Stream.Null);
        await Assert.ThrowsAsync<InvalidDataException>(() => invalid.ReceiveAsync(Token));
    }

    [Fact]
    public async Task SendAsync_ClosedPeer_ThrowsFrameChannelException()
    {
        using var server = new AnonymousPipeServerStream(PipeDirection.Out);
        using var client = new AnonymousPipeClientStream(PipeDirection.In, server.ClientSafePipeHandle);
        client.Dispose();
        await using var channel = new StreamFrameChannel(Stream.Null, server);
        await Assert.ThrowsAsync<FrameChannelException>(() => channel.SendAsync(new HelloFrame("ws1", 4), Token));
    }

    [Fact]
    public async Task ReceiveAsync_AfterAbort_ThrowsFrameChannelException()
    {
        var channel = new StreamFrameChannel(new MemoryStream("{}"u8.ToArray()), Stream.Null);
        channel.Abort();
        await Assert.ThrowsAsync<FrameChannelException>(() => channel.ReceiveAsync(Token));
        await channel.DisposeAsync();
    }
}
