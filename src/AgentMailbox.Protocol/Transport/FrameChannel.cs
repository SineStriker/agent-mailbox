using System.Net.WebSockets;
using System.Text.Json;

using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// Sends and receives frames between a daemon and the hub, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <remarks>
/// Each transport derives from this class. The base class serializes frames, enforces
/// <see cref="ProtocolConstants.MaxFrameBytes"/>, serializes concurrent sends, and reports every
/// failure of the transport as <see cref="FrameChannelException"/>, therefore the routing code
/// handles all transports alike.
/// </remarks>
public abstract class FrameChannel : IAsyncDisposable
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    /// <summary>
    /// Sends <paramref name="frame"/>. Concurrent calls are sent one after another.
    /// </summary>
    /// <exception cref="FrameChannelException">Thrown if the transport fails.</exception>
    public async Task SendAsync(Frame frame, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(frame, ProtocolJsonContext.Default.Frame);
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SendCoreAsync(payload, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new FrameChannelException(ex.Message, ex);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Receives the next frame.
    /// </summary>
    /// <returns>The frame, or <see langword="null"/> if the peer closed the channel.</returns>
    /// <exception cref="InvalidDataException">Thrown if the frame exceeds the size limit or is not valid.</exception>
    /// <exception cref="FrameChannelException">Thrown if the transport fails.</exception>
    public async Task<Frame?> ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await ReceiveCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsTransportFailure(ex))
        {
            throw new FrameChannelException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Closes the transport at once, without a closing handshake. Pending sends and receives fail.
    /// </summary>
    public abstract void Abort();

    /// <inheritdoc/>
    public virtual ValueTask DisposeAsync()
    {
        _sendLock.Dispose();
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// Sends one serialized frame.
    /// </summary>
    protected abstract Task SendCoreAsync(byte[] payload, CancellationToken cancellationToken);

    /// <summary>
    /// Receives one frame, or returns <see langword="null"/> if the peer closed the channel.
    /// </summary>
    protected abstract Task<Frame?> ReceiveCoreAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Deserializes a frame received by a transport.
    /// </summary>
    /// <exception cref="InvalidDataException">Thrown if <paramref name="payload"/> is not a valid frame.</exception>
    protected static Frame Deserialize(ReadOnlySpan<byte> payload)
    {
        try
        {
            return JsonSerializer.Deserialize(payload, ProtocolJsonContext.Default.Frame)
                ?? throw new InvalidDataException("The frame is null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The frame is not valid: {ex.Message}", ex);
        }
    }

    private static bool IsTransportFailure(Exception ex) =>
        ex is WebSocketException or (IOException and not FrameChannelException) or ObjectDisposedException;
}
