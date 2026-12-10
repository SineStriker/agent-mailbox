using System.Net.Sockets;
using System.Text;
using System.Text.Json;

using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Relay;

/// <summary>
/// Implements <c>mailbox-hub relay</c>, which forwards one SSH connection of a daemon to the local socket of the hub, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <remarks>
/// The forced command of the SSH key starts the relay and fixes the machine. The relay reads the
/// <see cref="StreamPreamble"/> of the daemon, sends a <see cref="RelayHeader"/> with that machine to the
/// hub, and then copies bytes in both directions without parsing frames.
/// </remarks>
internal static class RelayCommand
{
    /// <summary>
    /// The time within which the daemon must send its preamble.
    /// </summary>
    public static readonly TimeSpan PreambleTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The largest accepted preamble line, in bytes.
    /// </summary>
    public const int MaxPreambleBytes = 1024;

    /// <summary>
    /// Relays between the daemon on <paramref name="input"/> and <paramref name="output"/> and the hub on <paramref name="socketPath"/>.
    /// </summary>
    /// <returns>The exit code: 0 after the connection ends, 1 if the hub is unavailable or the preamble is invalid, 2 if <paramref name="machine"/> is invalid.</returns>
    public static async Task<int> RunAsync(string socketPath, string machine, Stream input, Stream output, TextWriter error, CancellationToken cancellationToken)
    {
        if (!Identifier.IsValid(machine))
        {
            await error.WriteLineAsync($"mailbox-hub relay: invalid machine identifier '{machine}'.");
            return 2;
        }

        StreamPreamble? preamble;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(PreambleTimeout);
            byte[]? line = await ReadLineAsync(input, timeout.Token);
            preamble = line is null ? null : JsonSerializer.Deserialize(line, ProtocolJsonContext.Default.StreamPreamble);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or OperationCanceledException)
        {
            preamble = null;
        }

        if (preamble is null)
        {
            await SendErrorAsync(output, ErrorCodes.InvalidRequest, "The daemon did not send a valid preamble.");
            return 1;
        }

        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken);
        }
        catch (SocketException ex)
        {
            socket.Dispose();
            await error.WriteLineAsync($"mailbox-hub relay: cannot connect to {socketPath}: {ex.Message}");
            await SendErrorAsync(output, ErrorCodes.HubUnavailable, "The hub is not running.");
            return 1;
        }

        await using var hub = new NetworkStream(socket, ownsSocket: true);
        await new JsonLineChannel(hub).WriteAsync(new RelayHeader(machine, preamble.Protocol), ProtocolJsonContext.Default.RelayHeader, cancellationToken);

        Task upstream = CopyThenShutdownAsync(input, hub, socket, cancellationToken);
        Task downstream = hub.CopyToAsync(output, cancellationToken);

        // The connection ends when the hub closes it, or when the daemon closes its side and the hub
        // has answered the shutdown by closing as well.
        try
        {
            await downstream;
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
        }

        return 0;

        static async Task CopyThenShutdownAsync(Stream from, NetworkStream to, Socket socket, CancellationToken cancellationToken)
        {
            try
            {
                await from.CopyToAsync(to, cancellationToken);
                socket.Shutdown(SocketShutdown.Send);
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException or OperationCanceledException)
            {
            }
        }
    }

    /// <summary>
    /// Reads one line byte by byte, therefore no byte after the line feed is consumed.
    /// </summary>
    /// <returns>The line without the line feed, or <see langword="null"/> if the stream ended first.</returns>
    private static async Task<byte[]?> ReadLineAsync(Stream input, CancellationToken cancellationToken)
    {
        var line = new List<byte>();
        byte[] one = new byte[1];
        while (true)
        {
            if (await input.ReadAsync(one, cancellationToken) == 0)
            {
                return null;
            }

            if (one[0] == (byte)'\n')
            {
                return [.. line];
            }

            if (line.Count == MaxPreambleBytes)
            {
                throw new InvalidDataException("The preamble is too long.");
            }

            line.Add(one[0]);
        }
    }

    private static async Task SendErrorAsync(Stream output, string code, string detail)
    {
        byte[] frame = JsonSerializer.SerializeToUtf8Bytes<Frame>(new ErrorFrame(code, detail), ProtocolJsonContext.Default.Frame);
        await output.WriteAsync(frame);
        await output.WriteAsync(Encoding.UTF8.GetBytes("\n"));
        await output.FlushAsync();
    }
}
