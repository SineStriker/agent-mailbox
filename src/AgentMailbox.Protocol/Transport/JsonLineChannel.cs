using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AgentMailbox.Protocol.Transport;

/// <summary>
/// Reads and writes values as lines of UTF-8 JSON over a stream, or over a pair of streams.
/// </summary>
/// <remarks>
/// The local socket between the CLI and the daemon, the SSH transport and the local socket of the hub use this format. Each value occupies one line
/// terminated by a line feed. JSON serialization escapes line feeds inside strings, therefore a
/// serialized value never contains a raw line feed. The channel does not own the streams.
/// </remarks>
public sealed class JsonLineChannel
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly byte[] _buffer = new byte[16 * 1024];
    private int _bufferStart;
    private int _bufferEnd;

    /// <summary>
    /// Initializes a channel over <paramref name="stream"/>.
    /// </summary>
    public JsonLineChannel(Stream stream)
        : this(stream, stream)
    {
    }

    /// <summary>
    /// Initializes a channel that reads from <paramref name="input"/> and writes to <paramref name="output"/>.
    /// </summary>
    public JsonLineChannel(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>
    /// Serializes <paramref name="value"/> and writes it as one line.
    /// </summary>
    public async Task WriteAsync<T>(T value, JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        await _output.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await _output.WriteAsync("\n"u8.ToArray(), cancellationToken).ConfigureAwait(false);
        await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the next line and deserializes it.
    /// </summary>
    /// <returns>The value, or <see langword="null"/> if the stream ended before a line started.</returns>
    /// <exception cref="InvalidDataException">
    /// Thrown if the line exceeds <see cref="ProtocolConstants.MaxFrameBytes"/>, the stream ends inside a line, or the line is not valid JSON for <typeparamref name="T"/>.
    /// </exception>
    public async Task<T?> ReadAsync<T>(JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
        where T : class
    {
        var line = new ArrayBufferWriter<byte>();
        while (true)
        {
            if (_bufferStart == _bufferEnd)
            {
                _bufferStart = 0;
                _bufferEnd = await _input.ReadAsync(_buffer, cancellationToken).ConfigureAwait(false);
                if (_bufferEnd == 0)
                {
                    if (line.WrittenCount == 0)
                    {
                        return null;
                    }

                    throw new InvalidDataException("The stream ended inside a line.");
                }
            }

            ReadOnlySpan<byte> available = _buffer.AsSpan(_bufferStart, _bufferEnd - _bufferStart);
            int newline = available.IndexOf((byte)'\n');
            int take = newline < 0 ? available.Length : newline;
            if (line.WrittenCount + take > ProtocolConstants.MaxFrameBytes)
            {
                throw new InvalidDataException("The line exceeds the maximum frame size.");
            }

            line.Write(available[..take]);
            if (newline < 0)
            {
                _bufferStart = _bufferEnd;
                continue;
            }

            _bufferStart += newline + 1;
            break;
        }

        try
        {
            return JsonSerializer.Deserialize(line.WrittenSpan, typeInfo)
                ?? throw new InvalidDataException("The line is null.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"The line is not valid: {ex.Message}", ex);
        }
    }
}
