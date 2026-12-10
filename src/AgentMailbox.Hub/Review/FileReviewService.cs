using System.Text;
using System.Text.Json;

using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Holds file writes for review, executes approved writes and notifies the requesting agent, see <c>docs/FileTool.md</c> section 12.
/// </summary>
/// <remarks>
/// <para>
/// Before a write is held, the target daemon previews it. A write that fails a check of the target,
/// for example the deny list or the expected hash, is answered with that error and never reaches a
/// reviewer. The preview fixes the expected hash of every patch and deletion, therefore the target
/// executes exactly the change that the reviewers saw, or reports a conflict.
/// </para>
/// <para>
/// A write is reviewed by the owners of the requesting machine, then by the owners of the target, as
/// the policies require. After the approval the hub sends the write to the target when the target is
/// connected, and discards it if the target does not connect within <see cref="Expiry"/>.
/// </para>
/// </remarks>
internal sealed class FileReviewService
{
    /// <summary>
    /// The time after the approval within which the target must connect.
    /// </summary>
    public static readonly TimeSpan Expiry = TimeSpan.FromDays(7);

    /// <summary>
    /// The agent name that represents the file tool of the target in the review display.
    /// </summary>
    public const string DisplayAgent = "files";

    private readonly HubStore _store;
    private readonly PolicyEvaluator _policies;
    private readonly FileRequestSender _sender;
    private readonly ConnectionRegistry _registry;
    private readonly Dispatcher _dispatcher;
    private readonly TimeProvider _time;
    private readonly ILogger<FileReviewService> _logger;

    public FileReviewService(HubStore store, PolicyEvaluator policies, FileRequestSender sender, ConnectionRegistry registry, Dispatcher dispatcher, TimeProvider time,
        ILogger<FileReviewService> logger)
    {
        _registry = registry;
        _store = store;
        _policies = policies;
        _sender = sender;
        _dispatcher = dispatcher;
        _time = time;
        _logger = logger;
    }

    /// <summary>
    /// Previews <paramref name="request"/> on its target and holds it for the first required review.
    /// </summary>
    /// <param name="request">The write request, with <see cref="FileRequestFrame.Source"/> set to the authenticated machine.</param>
    /// <param name="outbound">Whether the outbound policy of the requesting machine requires a review.</param>
    /// <param name="cancellationToken">The token that cancels the preview.</param>
    /// <returns>The response to the requesting machine: the identifier of the held write, or the error of the preview.</returns>
    public async Task<FileResponseFrame> HoldAsync(FileRequestFrame request, bool outbound, CancellationToken cancellationToken)
    {
        string source = request.Source!;
        string writeId = MessageId.New(_time.GetUtcNow());
        request = request with { WriteId = writeId };
        FileResponseFrame preview = await _sender.SendAsync(request with { Query = request.Query with { Preview = true } }, cancellationToken);
        if (preview.Error is not null || preview.Result is not { } result)
        {
            return preview;
        }

        FileQuery pinned;
        var shown = new StringBuilder();
        List<FileBatchEntry>? entries = null;
        if (request.Query.Operation == FileOperation.Batch)
        {
            IReadOnlyList<FileQuery> operations = request.Query.Operations!;
            if (result.Results is not { } previews || previews.Count != operations.Count)
            {
                return new FileResponseFrame(request.RequestId, ErrorCodes.Internal, $"Machine {request.Target} returned an invalid preview.");
            }

            var kept = new List<FileQuery>();
            entries = [];
            var excluded = new StringBuilder();
            for (int i = 0; i < operations.Count; i++)
            {
                if (previews[i].Error is { } error)
                {
                    entries.Add(previews[i]);
                    excluded.Append(CultureInfoText($"- {OperationText(operations[i])}: {error}: {previews[i].Detail}\n"));
                    continue;
                }

                kept.Add(Pin(operations[i], previews[i].Result));
                entries.Add(new FileBatchEntry(new FileResult(PendingReview: writeId)));
                shown.Append(previews[i].Result?.Preview).Append('\n');
            }

            if (kept.Count == 0)
            {
                // Every operation fails on the target, therefore nothing is left to review.
                return new FileResponseFrame(request.RequestId, Result: new FileResult(Results: entries));
            }

            if (excluded.Length > 0)
            {
                shown.Append("The following operations fail on the target and are not part of this review:\n").Append(excluded);
            }

            pinned = request.Query with { Operations = kept };
        }
        else
        {
            pinned = Pin(request.Query, result);
            shown.Append(result.Preview);
        }

        int count = pinned.Operations?.Count ?? 1;
        MailMessage display = Display(writeId, request, pinned, count, shown.ToString());
        var write = new StoredFileWrite(writeId, source, request.Agent, request.Target, pinned, outbound ? StoredFileWrite.OutboundReview : StoredFileWrite.InboundReview);
        _store.AddFileWrite(write, display, outbound ? ReviewStage.Outbound : ReviewStage.Inbound, outbound ? source : request.Target);
        var response = new FileResponseFrame(request.RequestId, Result: new FileResult(PendingReview: writeId, Results: entries));
        _sender.Audit(request with { Query = pinned }, response, "pending_review");
        _logger.LogInformation("Held file write {Id} of {Agent}@{Source} to {Target} for {Stage} review",
            writeId, request.Agent, source, request.Target, outbound ? "outbound" : "inbound");
        return response;
    }

    /// <summary>
    /// Approves the file review item <paramref name="item"/>, and executes the write once every required review approved it.
    /// </summary>
    public ReviewResult Approve(string userName, ReviewItem item)
    {
        if (_store.GetFileWrite(item.WriteId!) is not { } write)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        bool inbound = item.Stage == ReviewStage.Outbound && _policies.FileWriteReview(write.Source, write.Agent, write.Target).Inbound;
        (ReviewOutcome outcome, string? approved) = _store.ApproveFileItem(item.Id, userName, inbound);
        if (outcome != ReviewOutcome.Done)
        {
            return new ReviewResult(outcome);
        }

        _logger.LogInformation("{User} approved the {Stage} review of file write {Id}", userName, ReviewStageText.Format(item.Stage), write.Id);
        if (approved is not null)
        {
            // The reviewer does not wait for the target, which may be offline or slow.
            _ = Task.Run(() => ExecuteAsync(approved));
        }

        return new ReviewResult(ReviewOutcome.Done);
    }

    /// <summary>
    /// Rejects the file review item <paramref name="item"/> and notifies the requesting agent.
    /// </summary>
    public async Task<ReviewResult> RejectAsync(string userName, ReviewItem item, string comment, CancellationToken cancellationToken)
    {
        if (_store.GetFileWrite(item.WriteId!) is not { } write)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        string body = $"""
            The {ReviewStageText.Format(item.Stage)} review of machine {item.Machine} rejected file write {write.Id} to {write.Target}.
            Reviewer: {userName}

            {(comment.Length == 0 ? "(no comment)" : comment)}
            """;
        MailMessage notice = Notice(write, $"Rejected: file write to {write.Target}:{write.Query.Root}", body);
        ReviewOutcome outcome = _store.RejectFileItem(item.Id, userName, comment, notice);
        if (outcome != ReviewOutcome.Done)
        {
            return new ReviewResult(outcome);
        }

        _logger.LogInformation("{User} rejected the {Stage} review of file write {Id}", userName, ReviewStageText.Format(item.Stage), write.Id);
        await _dispatcher.DispatchAsync(notice.Id, cancellationToken);
        return new ReviewResult(ReviewOutcome.Done);
    }

    /// <summary>
    /// Executes the approved writes to <paramref name="machineId"/> after it connected.
    /// </summary>
    public async Task OnConnectedAsync(string machineId)
    {
        await ExpireStaleAsync();
        foreach (string writeId in _store.ApprovedFileWrites(machineId))
        {
            await ExecuteAsync(writeId);
        }
    }

    /// <summary>
    /// Discards the approved writes whose target did not connect within <see cref="Expiry"/>, and notifies their agents.
    /// </summary>
    public async Task ExpireStaleAsync()
    {
        foreach (string writeId in _store.StaleFileWrites(_time.GetUtcNow() - Expiry))
        {
            if (_store.GetFileWrite(writeId) is not { } write)
            {
                continue;
            }

            MailMessage notice = Notice(write, $"Expired: file write to {write.Target}:{write.Query.Root}",
                $"File write {write.Id} was approved, but machine {write.Target} did not connect within {Expiry.TotalDays:0} days. The write was discarded and not executed.");
            if (_store.FinishFileWrite(writeId, StoredFileWrite.Approved, StoredFileWrite.Expired, null, notice))
            {
                _logger.LogInformation("File write {Id} expired", writeId);
                await _dispatcher.DispatchAsync(notice.Id, CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// Sends the approved write <paramref name="writeId"/> to its target and notifies the requesting agent of the outcome.
    /// </summary>
    public Task ExecuteAsync(string writeId) => ExecuteAsync(writeId, attempts: 3);

    private async Task ExecuteAsync(string writeId, int attempts)
    {
        try
        {
            if (!_store.ClaimFileWrite(writeId) || _store.GetFileWrite(writeId) is not { } write)
            {
                return;
            }

            var request = new FileRequestFrame(writeId, write.Agent, write.Target, write.Query, write.Source, writeId);
            FileResponseFrame response = await _sender.SendAsync(request, CancellationToken.None);
            if (response.Error == ErrorCodes.TargetOffline)
            {
                // The write is sent again when the target connects. A target that connected after this
                // attempt found it offline, but before the release, skipped the write because the write was
                // claimed, therefore the release checks the connection again.
                _store.ReleaseFileWrite(writeId);
                if (attempts > 1 && _registry.Find(write.Target) is not null)
                {
                    await ExecuteAsync(writeId, attempts - 1);
                }

                return;
            }

            MailMessage notice = Notice(write, $"{(Succeeded(response) ? "Done" : "Failed")}: file write to {write.Target}:{write.Query.Root}", Outcome(write, response));
            if (_store.FinishFileWrite(writeId, StoredFileWrite.Executing, StoredFileWrite.Done,
                    JsonSerializer.Serialize(response, ProtocolJsonContext.Default.Frame), notice))
            {
                _logger.LogInformation("Executed file write {Id}: {Result}", writeId, response.Error ?? "ok");
                await _dispatcher.DispatchAsync(notice.Id, CancellationToken.None);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not execute file write {Id}", writeId);
        }
    }

    /// <summary>
    /// Fixes the expected hash of a patch or deletion to the hash that the preview reported, so that
    /// the target executes the reviewed change or reports a conflict. A write already names its
    /// expected hash, or requires that the file does not exist.
    /// </summary>
    private static FileQuery Pin(FileQuery query, FileResult? preview) => query.Operation switch
    {
        FileOperation.Patch or FileOperation.Delete => query with { ExpectedSha256 = preview?.PreviousSha256 ?? query.ExpectedSha256, Preview = false },
        _ => query with { Preview = false },
    };

    private MailMessage Display(string writeId, FileRequestFrame request, FileQuery pinned, int count, string previews)
    {
        string subject = pinned.Operation == FileOperation.Batch
            ? $"File writes to {request.Target}:{pinned.Root} ({count} operations)"
            : $"File write: {OperationText(pinned)} on {request.Target}";
        string body = $"""
            Agent {request.Agent}@{request.Source} requests {count} file {(count == 1 ? "operation" : "operations")} on machine {request.Target}, root {pinned.Root}.
            Write: {writeId}

            {previews}
            """;
        return new MailMessage
        {
            Id = writeId,
            Thread = writeId,
            From = new AgentAddress(request.Agent, request.Source!),
            To = [new AgentAddress(DisplayAgent, request.Target)],
            Kind = MessageKind.Message,
            Subject = Cut(subject, ProtocolConstants.MaxSubjectLength),
            Body = CutBytes(body.ReplaceLineEndings("\n"), ProtocolConstants.MaxBodyBytes),
            CreatedAt = _time.GetUtcNow(),
        };
    }

    private MailMessage Notice(StoredFileWrite write, string subject, string body)
    {
        string id = MessageId.New(_time.GetUtcNow());
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = RejectionNotice.Sender,
            To = [new AgentAddress(write.Agent, write.Source)],
            Kind = MessageKind.Message,
            Subject = Cut(subject, ProtocolConstants.MaxSubjectLength),
            Body = CutBytes(body.ReplaceLineEndings("\n"), ProtocolConstants.MaxBodyBytes),
            CreatedAt = _time.GetUtcNow(),
        };
    }

    private static bool Succeeded(FileResponseFrame response) =>
        response.Error is null && (response.Result?.Results?.All(entry => entry.Error is null) ?? true);

    private static string Outcome(StoredFileWrite write, FileResponseFrame response)
    {
        var text = new StringBuilder();
        text.Append(CultureInfoText($"File write {write.Id} was approved and sent to {write.Target}.\n\n"));
        if (response.Error is { } error)
        {
            text.Append(error == ErrorCodes.Timeout
                ? CultureInfoText($"{write.Target} did not answer in time. The outcome is unknown; check the files before writing again.\n")
                : CultureInfoText($"{write.Target} rejected the write: {error}: {response.Detail}\n"));
            return text.ToString();
        }

        IReadOnlyList<FileQuery> operations = write.Query.Operation == FileOperation.Batch ? write.Query.Operations! : [write.Query];
        IReadOnlyList<FileBatchEntry> entries = write.Query.Operation == FileOperation.Batch
            ? response.Result?.Results ?? []
            : [new FileBatchEntry(response.Result)];
        for (int i = 0; i < operations.Count && i < entries.Count; i++)
        {
            text.Append(entries[i].Error is { } failed
                ? CultureInfoText($"failed  {OperationText(operations[i])}: {failed}: {entries[i].Detail}\n")
                : CultureInfoText($"ok      {OperationText(operations[i])}{(entries[i].Result?.Sha256 is { } sha ? $" sha256 {sha}" : "")}\n"));
        }

        return text.ToString();
    }

    private static string OperationText(FileQuery query)
    {
        string name = JsonSerializer.Serialize(query.Operation, ProtocolJsonContext.Default.FileOperation).Trim('"');
        return query.Operation == FileOperation.Move ? $"{name} {query.Root}/{query.Path} to {query.Destination}" : $"{name} {query.Root}/{query.Path}";
    }

    private static string CultureInfoText(FormattableString text) => FormattableString.Invariant(text);

    private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];

    private static string CutBytes(string value, int bytes)
    {
        if (Encoding.UTF8.GetByteCount(value) <= bytes)
        {
            return value;
        }

        const string note = "\n[Truncated at the size limit of a message.]\n";
        int length = Math.Min(value.Length, bytes - note.Length);
        while (length > 0 && Encoding.UTF8.GetByteCount(value.AsSpan(0, length)) > bytes - note.Length)
        {
            length -= Math.Max(1, (Encoding.UTF8.GetByteCount(value.AsSpan(0, length)) - (bytes - note.Length)) / 4);
        }

        if (length > 0 && char.IsHighSurrogate(value[length - 1]))
        {
            length--;
        }

        return value[..length] + note;
    }
}
