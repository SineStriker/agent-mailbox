using System.Globalization;
using System.Net;
using System.Net.WebSockets;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.IntegrationTests;

public sealed class HubSecurityTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-registered-token")]
    public async Task Connect_WithoutValidToken_IsRefused(string? token)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader(ProtocolConstants.ProtocolVersionHeader, ProtocolConstants.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
        if (token is not null)
        {
            socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        }

        socket.Options.CollectHttpResponseDetails = true;
        await Assert.ThrowsAsync<WebSocketException>(() => socket.ConnectAsync(DaemonConfig.ToWebSocketUri(_cluster.HubUrl), TestContext.Current.CancellationToken));
        Assert.Equal(HttpStatusCode.Unauthorized, socket.HttpStatusCode);
    }

    [Fact]
    public async Task Send_AsAgentOfAnotherMachine_IsRejected()
    {
        // A daemon holding the token of ws1 tries to send a message that claims to come from gpu2.
        FrameChannel channel = await ConnectAsync("ws1");
        string id = MessageId.New();
        var forged = new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("codex@gpu2"),
            To = [AgentAddress.Parse("claude@ws1")],
            Subject = "forged",
            CreatedAt = DateTimeOffset.UtcNow,
        };

        await channel.SendAsync(new MessageSendFrame(forged), TestContext.Current.CancellationToken);
        Frame? reply = await channel.ReceiveAsync(TestContext.Current.CancellationToken);

        ErrorFrame error = Assert.IsType<ErrorFrame>(reply);
        Assert.Equal(ErrorCodes.SenderMismatch, error.Code);
        Assert.Equal(id, error.MessageId);
    }

    [Fact]
    public async Task Ack_ForMessageOfAnotherMachine_ChangesNothing()
    {
        // ws1 sends to codex@gpu2. A daemon of ws1 must not be able to mark the message as read for gpu2.
        FrameChannel ws1 = await ConnectAsync("ws1");
        string id = MessageId.New();
        var message = new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Subject = "s",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await ws1.SendAsync(new MessageSendFrame(message), TestContext.Current.CancellationToken);
        Assert.IsType<MessageSubmittedFrame>(await ws1.ReceiveAsync(TestContext.Current.CancellationToken));
        MessageReceiptFrame routed = Assert.IsType<MessageReceiptFrame>(await ws1.ReceiveAsync(TestContext.Current.CancellationToken));
        Assert.Equal((id, DeliveryStatus.Routed), (routed.MessageId, routed.Status));

        await ws1.SendAsync(new MessageAckFrame(id, DeliveryStatus.Read, "codex"), TestContext.Current.CancellationToken);
        await ws1.SendAsync(new MessageAckFrame(id, DeliveryStatus.Delivered), TestContext.Current.CancellationToken);

        // The hub answers the send frame of a probe message, which proves both acknowledgements were processed without a receipt.
        string probeId = MessageId.New();
        await ws1.SendAsync(new MessageSendFrame(message with { Id = probeId, Thread = probeId }), TestContext.Current.CancellationToken);
        Frame? next = await ws1.ReceiveAsync(TestContext.Current.CancellationToken);
        MessageSubmittedFrame submitted = Assert.IsType<MessageSubmittedFrame>(next);
        Assert.Equal(probeId, submitted.MessageId);
    }

    private async Task<FrameChannel> ConnectAsync(string machineId)
    {
        string token = await File.ReadAllTextAsync(_cluster.TokenPath(machineId), TestContext.Current.CancellationToken);
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");
        socket.Options.SetRequestHeader(ProtocolConstants.ProtocolVersionHeader, ProtocolConstants.ProtocolVersion.ToString(CultureInfo.InvariantCulture));
        await socket.ConnectAsync(DaemonConfig.ToWebSocketUri(_cluster.HubUrl), TestContext.Current.CancellationToken);
        var channel = new WebSocketFrameChannel(socket, ownsSocket: true);
        Assert.IsType<HelloFrame>(await channel.ReceiveAsync(TestContext.Current.CancellationToken));
        return channel;
    }
}
