using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Handles the frames of a session, applies the review policies to submitted messages and forwards messages and receipts between machines.
/// </summary>
/// <remarks>
/// Every state change is stored before it is forwarded. A forwarded frame that is lost because the
/// receiving machine disconnects is sent again when the machine reconnects, see <see cref="RunSessionAsync"/>.
/// </remarks>
internal sealed class MessageRouter
{
    private readonly HubStore _store;
    private readonly PolicyEvaluator _policies;
    private readonly Dispatcher _dispatcher;
    private readonly ReviewFrameHandler _review;
    private readonly FileRouter _files;
    private readonly FileReviewService _fileReviews;
    private readonly MachineDirectory _directory;
    private readonly ILogger<MessageRouter> _logger;

    /// <summary>
    /// Initializes a router.
    /// </summary>
    public MessageRouter(HubStore store, PolicyEvaluator policies, Dispatcher dispatcher, ReviewFrameHandler review, FileRouter files, FileReviewService fileReviews, MachineDirectory directory, ILogger<MessageRouter> logger)
    {
        _directory = directory;
        _fileReviews = fileReviews;
        _files = files;
        _store = store;
        _policies = policies;
        _dispatcher = dispatcher;
        _review = review;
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

        await _dispatcher.FlushReceiptsAsync(session.MachineId, cancellationToken);

        // Approved file writes wait for their target. They run outside the frame loop, which receives their responses.
        _ = _fileReviews.OnConnectedAsync(session.MachineId);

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
        ReviewListFrame list => _review.HandleAsync(session, list, cancellationToken),
        ReviewActionFrame action => _review.HandleAsync(session, action, cancellationToken),
        FileRequestFrame request => _files.HandleRequestAsync(session, request, cancellationToken),
        FileResponseFrame response => _files.HandleResponseAsync(session, response, cancellationToken),
        MachineInfoFrame info => _directory.HandleInfoAsync(session, info, cancellationToken),
        DirectoryListFrame list => _directory.HandleListAsync(session, list, cancellationToken),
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

        // Review policies are evaluated here and nowhere else, because a policy stored on the sending
        // machine could be changed by its agents, see docs/Design.md section 7.2.
        bool outboundReview = _policies.RequiresOutboundReview(message);
        IReadOnlySet<string> inboundReview = outboundReview ? new HashSet<string>() : _policies.InboundReviewMachines(message);
        InsertOutcome outcome = _store.InsertMessage(message, outboundReview, inboundReview);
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

        _logger.LogInformation("Message {Id} from {From} submitted{Review}", message.Id, message.From,
            outboundReview ? ", held for outbound review" : inboundReview.Count > 0 ? ", held for inbound review" : "");
        await _dispatcher.DispatchAsync(message.Id, cancellationToken);
        await _dispatcher.FlushReceiptsAsync(session.MachineId, cancellationToken);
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

        if (_store.FindSenderMachine(ack.MessageId) is { } senderMachine)
        {
            await _dispatcher.FlushReceiptsAsync(senderMachine, cancellationToken);
        }
    }

    private async Task RejectAsync(HubSession session, string messageId, string code, string detail, CancellationToken cancellationToken)
    {
        _logger.LogWarning("Rejected message {Id} from {Machine}: {Detail}", messageId, session.MachineId, detail);
        await session.Channel.SendAsync(new ErrorFrame(code, detail, messageId), cancellationToken);
    }
}
