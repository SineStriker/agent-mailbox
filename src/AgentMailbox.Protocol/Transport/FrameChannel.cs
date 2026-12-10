using System.Buffers;
using System.Net.WebSockets;
using System.Text.Json;

using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// Sends and receives frames over a WebSocket, one frame per text message.
/// </summary>
/// <remarks>
/// Sending is thread-safe. Receiving must be performed by one caller at a time, which matches the
/// single receive loop of the hub and the daemon. The channel does not own the WebSocket.
/// </remarks>
public sealed class FrameChannel
{
    private readonly WebSocket _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// Initializes a channel over an open WebSocket.
    /// </summary>
    public FrameChannel(WebSocket socket)
    {
        _socket = socket;
    }

    /// <summary>
    /// Serializes and sends <paramref name="frame"/> as one text message.
    /// </summary>
    public async Task SendAsync(Frame frame, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(frame, ProtocolJsonContext.Default.Frame);
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(payload, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Receives the next frame.
    /// </summary>
    /// <returns>The frame, or <see langword="null"/> if the peer closed the connection.</returns>
    /// <exception cref="InvalidDataException">
    /// Thrown if the message is binary, exceeds <see cref="ProtocolConstants.MaxFrameBytes"/>, or is not a valid frame.
    /// </exception>
    public async Task<Frame?> ReceiveAsync(CancellationToken cancellationToken)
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

        try
        {
            return JsonSerializer.Deserialize(message.WrittenSpan, ProtocolJsonContext.Default.Frame)
                ?? throw new InvalidDataException("The frame is null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The frame is not valid: {ex.Message}", ex);
        }
    }
}
