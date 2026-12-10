using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// Carries frames as lines of UTF-8 JSON over a pair of streams, for the SSH transport and the local socket of the hub.
/// </summary>
public sealed class StreamFrameChannel : FrameChannel
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly JsonLineChannel _lines;
    private readonly IAsyncDisposable? _owner;

    /// <summary>
    /// Initializes a channel that reads frames from <paramref name="input"/> and writes them to <paramref name="output"/>.
    /// </summary>
    /// <param name="input">The stream of received frames.</param>
    /// <param name="output">The stream of sent frames.</param>
    /// <param name="lines">The line channel over the streams, if lines were already read from them. Default: a new line channel.</param>
    /// <param name="owner">The resource that the channel disposes, for example the process of the transport. Default: none.</param>
    public StreamFrameChannel(Stream input, Stream output, JsonLineChannel? lines = null, IAsyncDisposable? owner = null)
    {
        _input = input;
        _output = output;
        _lines = lines ?? new JsonLineChannel(input, output);
        _owner = owner;
    }

    /// <inheritdoc/>
    public override void Abort()
    {
        _input.Dispose();
        _output.Dispose();
    }

    /// <inheritdoc/>
    public override async ValueTask DisposeAsync()
    {
        Abort();
        if (_owner is not null)
        {
            await _owner.DisposeAsync().ConfigureAwait(false);
        }

        await base.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task SendCoreAsync(byte[] payload, CancellationToken cancellationToken)
    {
        await _output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await _output.WriteAsync("\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override Task<Frame?> ReceiveCoreAsync(CancellationToken cancellationToken) =>
        _lines.ReadAsync(ProtocolJsonContext.Default.Frame, cancellationToken);
}
