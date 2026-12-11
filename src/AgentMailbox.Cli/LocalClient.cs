using System.Net.Sockets;

using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Cli;

/// <summary>
/// Sends requests to the local daemon over its Unix domain socket.
/// </summary>
/// <remarks>
/// The CLI never connects to the hub. Every request goes through the local daemon, which holds the
/// machine token, see <c>docs/Design.md</c> section 3.
/// </remarks>
internal sealed class LocalClient : IAsyncDisposable
{
    private readonly NetworkStream _stream;
    private readonly JsonLineChannel _channel;

    private LocalClient(NetworkStream stream)
    {
        _stream = stream;
        _channel = new JsonLineChannel(stream);
    }

    /// <summary>
    /// Connects to the daemon listening on <paramref name="socketPath"/>.
    /// </summary>
    /// <exception cref="SocketException">Thrown if no daemon listens on the socket.</exception>
    public static async Task<LocalClient> ConnectAsync(string socketPath, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        return new LocalClient(new NetworkStream(socket, ownsSocket: true));
    }

    /// <summary>
    /// Sends <paramref name="request"/> and returns the response.
    /// </summary>
    /// <exception cref="DaemonConnectionLostException">Thrown if the connection ends before the daemon returns a response.</exception>
    public async Task<LocalResponse> SendAsync(LocalRequest request, CancellationToken cancellationToken)
    {
        LocalResponse? response;
        try
        {
            await _channel.WriteAsync(request, ProtocolJsonContext.Default.LocalRequest, cancellationToken);
            response = await _channel.ReadAsync(ProtocolJsonContext.Default.LocalResponse, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or SocketException && ex is not DaemonConnectionLostException)
        {
            throw new DaemonConnectionLostException($"The connection to the daemon was lost: {ex.Message}", ex);
        }

        return response ?? throw new DaemonConnectionLostException("The daemon closed the connection without a response.");
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => _stream.DisposeAsync();
}
