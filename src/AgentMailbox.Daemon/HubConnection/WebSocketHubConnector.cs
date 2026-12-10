using System.Globalization;
using System.Net.WebSockets;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Daemon.HubConnection;

/// <summary>
/// Connects to the hub over WebSocket and authenticates with the machine token.
/// </summary>
internal sealed class WebSocketHubConnector : HubConnector
{
    private readonly DaemonConfig _config;

    public WebSocketHubConnector(DaemonConfig config)
    {
        _config = config;
    }

    /// <inheritdoc/>
    public override string Description => _config.HubUri.ToString();

    /// <inheritdoc/>
    public override async Task<FrameChannel> ConnectAsync(CancellationToken cancellationToken)
    {
        string token = (await File.ReadAllTextAsync(_config.TokenFile, cancellationToken)).Trim();
        var socket = new ClientWebSocket();
        try
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
            socket.Options.SetRequestHeader(ProtocolConstants.ProtocolVersionHeader, ProtocolConstants.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
            if (_config.HubCertificates is { } trusted)
            {
                socket.Options.RemoteCertificateValidationCallback = (_, certificate, chain, errors) => HubCertificateValidator.Validate(trusted, certificate, chain, errors);
            }

            await socket.ConnectAsync(_config.HubUri, cancellationToken);
            return new WebSocketFrameChannel(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
