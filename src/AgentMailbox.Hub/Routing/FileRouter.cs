using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Routes file requests between machines and records them in the audit log of the hub.
/// </summary>
/// <remarks>
/// <para>
/// The hub does not decide file permissions, as required by <c>docs/Design.md</c> section 6.2. It sets
/// the requesting machine from the authenticated session and forwards the request to the target,
/// whose daemon decides. The hub does not keep file content after forwarding it.
/// </para>
/// <para>
/// The hub replaces the request identifier of the requesting daemon with its own, because identifiers
/// chosen by different daemons may collide. A response is accepted only from the target of the request.
/// </para>
/// </remarks>
internal sealed class FileRouter
{
    private readonly ConnectionRegistry _registry;
    private readonly HubStore _store;
    private readonly TimeProvider _time;
    private readonly TimeSpan _timeout;
    private readonly PolicyEvaluator _policies;
    private readonly ILogger<FileRouter> _logger;
    private readonly ConcurrentDictionary<string, PendingRequest> _pending = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a router.
    /// </summary>
    public FileRouter(ConnectionRegistry registry, HubStore store, TimeProvider time, HubOptions options, PolicyEvaluator policies, ILogger<FileRouter> logger)
    {
        _policies = policies;
        _registry = registry;
        _store = store;
        _time = time;
        _timeout = options.FileRequestTimeout ?? HubOptions.DefaultFileRequestTimeout;
        _logger = logger;
    }

    /// <summary>
    /// Forwards a request from <paramref name="session"/> to its target, or answers at once if the target cannot be reached.
    /// </summary>
    public async Task HandleRequestAsync(HubSession session, FileRequestFrame frame, CancellationToken cancellationToken)
    {
        // The value of Source sent by the daemon is ignored. The authenticated machine of the session replaces it.
        FileRequestFrame request = frame with { Source = session.MachineId };
        string? error = null;
        string? detail = null;
        if (!Identifier.IsValid(frame.Agent) || !Identifier.IsValid(frame.Target))
        {
            (error, detail) = (ErrorCodes.InvalidRequest, "The agent and the target must be valid identifiers.");
        }
        else if (_store.FindUnknownMachines([frame.Target]).Count > 0)
        {
            (error, detail) = (ErrorCodes.UnknownMachine, $"Machine {frame.Target} is not registered.");
        }
        else if (frame.Query.Operation.IsWrite() && ReviewStages(session.MachineId, frame) is string stages)
        {
            // Holding write requests for review is not implemented. Rejecting them keeps the review that the owners configured.
            (error, detail) = (ErrorCodes.ReviewRequired, $"The {stages} policy requires a review of this write, and reviewed writes are not supported yet.");
        }
        else if (_registry.Find(frame.Target) is not { } target)
        {
            (error, detail) = (ErrorCodes.TargetOffline, $"Machine {frame.Target} is not connected.");
        }
        else
        {
            string hubId = Guid.NewGuid().ToString("N");
            var pending = new PendingRequest(session, request);
            _pending[hubId] = pending;
            try
            {
                await target.Channel.SendAsync(request with { RequestId = hubId }, cancellationToken);
                _ = ExpireAsync(hubId, cancellationToken);
                return;
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or InvalidOperationException)
            {
                _pending.TryRemove(hubId, out _);
                (error, detail) = (ErrorCodes.TargetOffline, $"Machine {frame.Target} disconnected.");
            }
        }

        await AnswerAsync(session, request, new FileResponseFrame(frame.RequestId, error, detail), cancellationToken);
    }

    /// <summary>
    /// Forwards a response from <paramref name="session"/> to the machine that made the request.
    /// </summary>
    public async Task HandleResponseAsync(HubSession session, FileResponseFrame frame, CancellationToken cancellationToken)
    {
        if (!_pending.TryGetValue(frame.RequestId, out PendingRequest? pending) || pending.Request.Target != session.MachineId)
        {
            _logger.LogWarning("Ignored a file response from {Machine} that answers no request to it", session.MachineId);
            return;
        }

        if (!_pending.TryRemove(frame.RequestId, out _))
        {
            return;
        }

        await AnswerAsync(pending.Origin, pending.Request, frame with { RequestId = pending.Request.RequestId }, cancellationToken);
    }

    private async Task ExpireAsync(string hubId, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_timeout, _time, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The session of the requesting machine ended. The request is discarded without an answer.
            _pending.TryRemove(hubId, out _);
            return;
        }

        if (_pending.TryRemove(hubId, out PendingRequest? pending))
        {
            var response = new FileResponseFrame(pending.Request.RequestId, ErrorCodes.Timeout,
                $"Machine {pending.Request.Target} did not answer within {_timeout.TotalSeconds:0} seconds.");
            await AnswerAsync(pending.Origin, pending.Request, response, CancellationToken.None);
        }
    }

    /// <summary>
    /// Records the outcome in the audit log and sends the response to the requesting machine.
    /// </summary>
    private async Task AnswerAsync(HubSession origin, FileRequestFrame request, FileResponseFrame response, CancellationToken cancellationToken)
    {
        FileResult? result = response.Error is null ? response.Result : null;
        if (request.Query is { Operation: FileOperation.Batch, Operations: { } operations } && result?.Results is { } entries && entries.Count == operations.Count)
        {
            // A batch is audited as its operations, as on the target machine.
            for (int i = 0; i < entries.Count; i++)
            {
                Audit(origin.MachineId, request, operations[i], entries[i].Error, entries[i].Result);
            }
        }
        else
        {
            Audit(origin.MachineId, request, request.Query, response.Error, result);
        }

        try
        {
            await origin.Channel.SendAsync(response, cancellationToken);
        }
        catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            _logger.LogInformation("Could not answer file request of {Machine}: {Reason}", origin.MachineId, ex.Message);
        }
    }

    /// <summary>
    /// Bounds a value taken from a request before it is stored.
    /// </summary>
    private void Audit(string source, FileRequestFrame request, FileQuery query, string? error, FileResult? result)
    {
        _store.AddFileAudit(new FileAuditRecord(
            _time.GetUtcNow(),
            source,
            Truncate(request.Agent),
            Truncate(request.Target),
            Truncate(query.Root),
            JsonSerializer.Serialize(query.Operation, ProtocolJsonContext.Default.FileOperation).Trim('"'),
            Truncate(query.Path),
            error ?? "ok",
            result?.Sha256 ?? result?.Status?.Sha256,
            result?.PreviousSha256,
            query.Operation == FileOperation.Move ? Truncate(query.Destination) : null));
    }

    private string? ReviewStages(string source, FileRequestFrame frame)
    {
        (bool outbound, bool inbound) = _policies.FileWriteReview(source, frame.Agent, frame.Target);
        return (outbound, inbound) switch
        {
            (true, true) => "outbound and inbound",
            (true, false) => "outbound",
            (false, true) => "inbound",
            _ => null,
        };
    }

    private static string Truncate(string? value) => value is null ? "" : value.Length > 4_096 ? value[..4_096] : value;

    /// <summary>
    /// A forwarded request that waits for the answer of its target.
    /// </summary>
    /// <param name="Origin">The session of the requesting machine.</param>
    /// <param name="Request">The request with the identifier chosen by the requesting daemon and the source set by the hub.</param>
    private sealed record PendingRequest(HubSession Origin, FileRequestFrame Request);
}
