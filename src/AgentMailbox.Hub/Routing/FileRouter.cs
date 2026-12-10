using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Routes file requests between daemons, see <c>docs/FileTool.md</c> sections 8 and 12.
/// </summary>
/// <remarks>
/// The hub never decides file permissions. It authenticates the requesting machine, applies the
/// review policies to write requests, forwards the request, and audits the outcome. Each request is
/// processed outside the frame loop of the requesting session, therefore a slow target does not
/// delay other frames of that session.
/// </remarks>
internal sealed class FileRouter
{
    private readonly HubStore _store;
    private readonly FileRequestSender _sender;
    private readonly PolicyEvaluator _policies;
    private readonly FileReviewService _reviews;
    private readonly ILogger<FileRouter> _logger;

    public FileRouter(HubStore store, FileRequestSender sender, PolicyEvaluator policies, FileReviewService reviews, ILogger<FileRouter> logger)
    {
        _store = store;
        _sender = sender;
        _policies = policies;
        _reviews = reviews;
        _logger = logger;
    }

    public async Task HandleRequestAsync(HubSession session, FileRequestFrame frame, CancellationToken cancellationToken)
    {
        // The values of Source and WriteId sent by the daemon are ignored. The authenticated machine of the session replaces Source.
        FileRequestFrame request = frame with { Source = session.MachineId, WriteId = null };
        string? error = null;
        string? detail = null;
        if (!Identifier.IsValid(frame.Agent) || !Identifier.IsValid(frame.Target))
        {
            (error, detail) = (ErrorCodes.InvalidRequest, "The agent and the target must be valid identifiers.");
        }
        else if (frame.Query.Preview)
        {
            (error, detail) = (ErrorCodes.InvalidRequest, "Only the hub requests previews.");
        }
        else if (_store.FindUnknownMachines([frame.Target]).Count > 0)
        {
            (error, detail) = (ErrorCodes.UnknownMachine, $"Machine {frame.Target} is not registered.");
        }

        if (error is not null)
        {
            var response = new FileResponseFrame(frame.RequestId, error, detail);
            _sender.Audit(request, response);
            await AnswerAsync(session, response, cancellationToken);
            return;
        }

        _ = ProcessAsync(session, request, cancellationToken);
    }

    public Task HandleResponseAsync(HubSession session, FileResponseFrame frame, CancellationToken cancellationToken)
    {
        _sender.Complete(session.MachineId, frame);
        return Task.CompletedTask;
    }

    private async Task ProcessAsync(HubSession session, FileRequestFrame request, CancellationToken cancellationToken)
    {
        try
        {
            FileResponseFrame response;
            (bool outbound, bool inbound) = request.Query.Operation.IsWrite()
                ? _policies.FileWriteReview(session.MachineId, request.Agent, request.Target)
                : (false, false);
            if (outbound || inbound)
            {
                response = await _reviews.HoldAsync(request, outbound, cancellationToken);
            }
            else
            {
                response = await _sender.SendAsync(request, cancellationToken);
            }

            await AnswerAsync(session, response, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The session of the requesting machine ended. The request is discarded without an answer.
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "File request of {Machine} failed", session.MachineId);
            await AnswerAsync(session, new FileResponseFrame(request.RequestId, ErrorCodes.Internal, "The hub could not process the request."), CancellationToken.None);
        }
    }

    private async Task AnswerAsync(HubSession origin, FileResponseFrame response, CancellationToken cancellationToken)
    {
        try
        {
            await origin.Channel.SendAsync(response, cancellationToken);
        }
        catch (Exception ex) when (ex is FrameChannelException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            _logger.LogInformation("Could not answer file request of {Machine}: {Reason}", origin.MachineId, ex.Message);
        }
    }
}
