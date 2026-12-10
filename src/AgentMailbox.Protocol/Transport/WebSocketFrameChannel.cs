using System.Buffers;
using System.Net.WebSockets;

using AgentMailbox.Protocol.Frames;

namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// Carries frames over a WebSocket. Each text message holds one JSON frame.
/// </summary>
public sealed class WebSocketFrameChannel : FrameChannel
{
    private readonly WebSocket _socket;
    private readonly bool _ownsSocket;

    /// <summary>
    /// Initializes a channel over <paramref name="socket"/>.
    /// </summary>
    /// <param name="socket">The connected WebSocket.</param>
    /// <param name="ownsSocket">Whether disposing the channel disposes <paramref name="socket"/>.</param>
    public WebSocketFrameChannel(WebSocket socket, bool ownsSocket = false)
    {
        _socket = socket;
        _ownsSocket = ownsSocket;
    }

    /// <inheritdoc/>
    public override ValueTask DisposeAsync()
    {
        if (_ownsSocket)
        {
            _socket.Dispose();
        }

        return base.DisposeAsync();
    }

    /// <inheritdoc/>
    public override void Abort() => _socket.Abort();

    /// <inheritdoc/>
    protected override Task SendCoreAsync(byte[] payload, CancellationToken cancellationToken) =>
        _socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken);

    /// <inheritdoc/>
    protected override async Task<Frame?> ReceiveCoreAsync(CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        var message = new ArrayBufferWriter<byte>();
        try
        {
            while (true)
            {
                ValueWebSocketReceiveResult result = await _socket.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }

                if (result.MessageType != WebSocketMessageType.Text)
                {
                    throw new InvalidDataException("Binary WebSocket messages are not part of the protocol.");
                }

                if (message.WrittenCount + result.Count > ProtocolConstants.MaxFrameBytes)
                {
                    throw new InvalidDataException("The frame exceeds the maximum frame size.");
                }

                message.Write(buffer.AsSpan(0, result.Count));
                if (result.EndOfMessage)
                {
                    break;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return Deserialize(message.WrittenSpan);
    }
}
