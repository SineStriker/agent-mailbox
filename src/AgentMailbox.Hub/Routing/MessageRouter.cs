using System.Net.WebSockets;

using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Handles the frames of a session and forwards messages and receipts between machines.
/// </summary>
/// <remarks>
/// Every state change is stored before it is forwarded. A forwarded frame that is lost because the
/// receiving machine disconnects is sent again when the machine reconnects, see <see cref="RunSessionAsync"/>.
/// </remarks>
internal sealed class MessageRouter
{
    private readonly HubStore _store;
    private readonly ConnectionRegistry _registry;
    private readonly ILogger<MessageRouter> _logger;

    /// <summary>
    /// Initializes a router.
    /// </summary>
    public MessageRouter(HubStore store, ConnectionRegistry registry, ILogger<MessageRouter> logger)
    {
        _store = store;
        _registry = registry;
        _logger = logger;
    }

    /// <summary>
    /// Greets the daemon, sends pending deliveries and receipts, then handles frames until the daemon disconnects.
    /// </summary>
    public async Task RunSessionAsync(HubSession session, CancellationToken cancellationToken)
    {
        await session.Channel.SendAsync(new HelloFrame(session.MachineId, ProtocolConstants.ProtocolVersion), cancellationToken);

        foreach (MailMessage message in _store.PendingDeliveries(session.MachineId))
        {
            await session.Channel.SendAsync(new MessageDeliverFrame(message), cancellationToken);
        }

        foreach (PendingReceipt receipt in _store.PendingReceipts(session.MachineId))
        {
            await session.Channel.SendAsync(new MessageReceiptFrame(receipt.MessageId, receipt.Recipient, receipt.Status), cancellationToken);
            _store.MarkNotified(receipt.MessageId, receipt.Recipient, receipt.Status);
        }

        while (true)
        {
            Frame? frame;
            try
            {
                frame = await session.Channel.ReceiveAsync(cancellationToken);
            }
            catch (InvalidDataException ex)
            {
                _logger.LogWarning("Closing session of {Machine}: {Reason}", session.MachineId, ex.Message);
                await session.Channel.SendAsync(new ErrorFrame(ErrorCodes.InvalidRequest, ex.Message), cancellationToken);
                return;
            }

            if (frame is null)
            {
                return;
            }

            await HandleAsync(session, frame, cancellationToken);
        }
    }

    private Task HandleAsync(HubSession session, Frame frame, CancellationToken cancellationToken) => frame switch
    {
        MessageSendFrame send => HandleSendAsync(session, send.Message, cancellationToken),
        MessageAckFrame ack => HandleAckAsync(session, ack, cancellationToken),
        _ => session.Channel.SendAsync(
            new ErrorFrame(ErrorCodes.InvalidRequest, $"A daemon must not send {frame.GetType().Name}."),
            cancellationToken),
    };

    private async Task HandleSendAsync(HubSession session, MailMessage message, CancellationToken cancellationToken)
    {
        // The hub does not trust the daemon, therefore the sender machine and the limits are checked again.
        if (message.From.Machine != session.MachineId)
        {
            await RejectAsync(session, message.Id, ErrorCodes.SenderMismatch,
                $"Machine {session.MachineId} cannot send as {message.From}.", cancellationToken);
            return;
        }

        string? violation = MessageValidator.Validate(message);
        if (violation is not null)
        {
            await RejectAsync(session, message.Id, ErrorCodes.InvalidRequest, violation, cancellationToken);
            return;
        }

        IReadOnlyList<string> unknown = _store.FindUnknownMachines(message.AllRecipients().Select(r => r.Machine));
        if (unknown.Count > 0)
        {
            await RejectAsync(session, message.Id, ErrorCodes.UnknownMachine,
                $"Unknown recipient machine: {string.Join(", ", unknown)}.", cancellationToken);
            return;
        }

        InsertOutcome outcome = _store.InsertMessage(message);
        if (outcome == InsertOutcome.Conflict)
        {
            await RejectAsync(session, message.Id, ErrorCodes.DuplicateMessage,
                "A different message with the same identifier exists.", cancellationToken);
            return;
        }

        await session.Channel.SendAsync(new MessageSubmittedFrame(message.Id), cancellationToken);
        if (outcome == InsertOutcome.AlreadyStored)
        {
            return;
        }

        _logger.LogInformation("Message {Id} from {From} submitted", message.Id, message.From);
        foreach (string machine in message.AllRecipients().Select(r => r.Machine).Distinct())
        {
            await TrySendAsync(machine, new MessageDeliverFrame(message), cancellationToken);
        }
    }

    private async Task HandleAckAsync(HubSession session, MessageAckFrame ack, CancellationToken cancellationToken)
    {
        IReadOnlyList<AgentAddress> changed;
        switch (ack.Status)
        {
            case DeliveryStatus.Delivered:
                changed = _store.MarkDelivered(ack.MessageId, session.MachineId);
                break;

            case DeliveryStatus.Read when ack.Agent is not null && Identifier.IsValid(ack.Agent):
                var reader = new AgentAddress(ack.Agent, session.MachineId);
                changed = _store.MarkRead(ack.MessageId, reader) ? [reader] : [];
                break;

            default:
                await session.Channel.SendAsync(
                    new ErrorFrame(ErrorCodes.InvalidRequest, "An acknowledgement must report delivered, or read with an agent.", ack.MessageId),
                    cancellationToken);
                return;
        }

        if (changed.Count == 0)
        {
            return;
        }

        string? senderMachine = _store.FindSenderMachine(ack.MessageId);
        if (senderMachine is null)
        {
            return;
        }

        foreach (AgentAddress recipient in changed)
        {
            if (await TrySendAsync(senderMachine, new MessageReceiptFrame(ack.MessageId, recipient, ack.Status), cancellationToken))
            {
                _store.MarkNotified(ack.MessageId, recipient, ack.Status);
            }
        }
    }

    private async Task RejectAsync(HubSession session, string messageId, string code, string detail, CancellationToken cancellationToken)
    {
        _logger.LogWarning("Rejected message {Id} from {Machine}: {Detail}", messageId, session.MachineId, detail);
        await session.Channel.SendAsync(new ErrorFrame(code, detail, messageId), cancellationToken);
    }

    /// <summary>
    /// Sends <paramref name="frame"/> to <paramref name="machineId"/> if the machine is connected.
    /// </summary>
    /// <returns>Whether the frame was sent.</returns>
    private async Task<bool> TrySendAsync(string machineId, Frame frame, CancellationToken cancellationToken)
    {
        HubSession? target = _registry.Find(machineId);
        if (target is null)
        {
            return false;
        }

        try
        {
            await target.Channel.SendAsync(frame, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The frame is resent from the store when the target reconnects.
            _logger.LogInformation("Could not forward to {Machine}: {Reason}", machineId, ex.Message);
            return false;
        }
    }
}
