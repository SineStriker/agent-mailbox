using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Executes the review actions of owners and forwards the resulting state changes.
/// </summary>
/// <remarks>
/// The caller authenticates the user. This service enforces ownership: every action applies only to
/// items of machines that the user owns, as required by <c>docs/Design.md</c> section 7.1.
/// </remarks>
internal sealed class ReviewService
{
    /// <summary>
    /// The maximum length of a rejection comment in characters.
    /// </summary>
    public const int MaxCommentLength = 10_000;

    private readonly HubStore _store;
    private readonly PolicyEvaluator _policies;
    private readonly Dispatcher _dispatcher;
    private readonly FileReviewService _files;
    private readonly ILogger<ReviewService> _logger;

    /// <summary>
    /// Initializes a review service.
    /// </summary>
    public ReviewService(HubStore store, PolicyEvaluator policies, Dispatcher dispatcher, FileReviewService files, ILogger<ReviewService> logger)
    {
        _files = files;
        _store = store;
        _policies = policies;
        _dispatcher = dispatcher;
        _logger = logger;
    }

    /// <summary>
    /// Returns the pending items of the machines that <paramref name="userName"/> owns, oldest first.
    /// </summary>
    /// <param name="userName">The authenticated user.</param>
    /// <param name="machine">Restricts the result to the items of this machine, or <see langword="null"/> for all owned machines.</param>
    public IReadOnlyList<ReviewItem> ListPending(string userName, string? machine = null) =>
        _store.PendingReviewItems(userName).Where(item => machine is null || item.Machine == machine).ToList();

    /// <summary>
    /// Approves an item, optionally after editing the subject and the body.
    /// </summary>
    /// <param name="userName">The authenticated user.</param>
    /// <param name="itemId">The identifier of the item.</param>
    /// <param name="edit">The edit, or <see langword="null"/> to approve the content unchanged.</param>
    /// <param name="cancellationToken">Cancels forwarding. The decision is stored before forwarding starts.</param>
    /// <param name="machine">Restricts the action to the items of this machine, or <see langword="null"/> for all owned machines.</param>
    public async Task<ReviewResult> ApproveAsync(string userName, string itemId, MessageEdit? edit, CancellationToken cancellationToken, string? machine = null)
    {
        ReviewItem? item = Find(userName, itemId, machine);
        if (item is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        if (item.WriteId is not null)
        {
            return edit is null
                ? _files.Approve(userName, item)
                : new ReviewResult(ReviewOutcome.Invalid, "A file write cannot be edited. Reject it and ask the agent for a new one.");
        }

        MailMessage? edited = null;
        if (edit is not null)
        {
            edited = item.Content with
            {
                Subject = edit.Subject ?? item.Content.Subject,
                Body = edit.Body ?? item.Content.Body,
            };
            if (MessageValidator.Validate(edited) is { } violation)
            {
                return new ReviewResult(ReviewOutcome.Invalid, violation);
            }
        }

        IReadOnlySet<string> inboundReview = item.Stage == ReviewStage.Outbound
            ? _policies.InboundReviewMachines(item.Content)
            : new HashSet<string>();
        ReviewOutcome outcome = _store.ApproveReviewItem(itemId, userName, edited, inboundReview);
        if (outcome != ReviewOutcome.Done)
        {
            return new ReviewResult(outcome);
        }

        _logger.LogInformation("{User} approved the {Stage} review of message {Id} on {Machine}{Edited}",
            userName, ReviewStageText.Format(item.Stage), item.Content.Id, item.Machine, edited is null ? "" : " with edits");
        await _dispatcher.DispatchAsync(item.Content.Id, cancellationToken);
        await _dispatcher.FlushReceiptsAsync(item.Content.From.Machine, cancellationToken);
        return new ReviewResult(ReviewOutcome.Done);
    }

    /// <summary>
    /// Rejects an item and sends the rejection notice to the sending agent.
    /// </summary>
    /// <param name="userName">The authenticated user.</param>
    /// <param name="itemId">The identifier of the item.</param>
    /// <param name="comment">The rejection comment, possibly empty.</param>
    /// <param name="cancellationToken">Cancels forwarding. The decision is stored before forwarding starts.</param>
    /// <param name="machine">Restricts the action to the items of this machine, or <see langword="null"/> for all owned machines.</param>
    public async Task<ReviewResult> RejectAsync(string userName, string itemId, string comment, CancellationToken cancellationToken, string? machine = null)
    {
        if (comment.Length > MaxCommentLength)
        {
            return new ReviewResult(ReviewOutcome.Invalid, $"The comment exceeds {MaxCommentLength} characters.");
        }

        ReviewItem? item = Find(userName, itemId, machine);
        if (item is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        if (item.WriteId is not null)
        {
            return await _files.RejectAsync(userName, item, comment, cancellationToken);
        }

        MailMessage notice = RejectionNotice.Create(item.Content, item.Stage, item.Machine, userName, comment, DateTimeOffset.UtcNow);
        ReviewOutcome outcome = _store.RejectReviewItem(itemId, userName, comment, notice);
        if (outcome != ReviewOutcome.Done)
        {
            return new ReviewResult(outcome);
        }

        _logger.LogInformation("{User} rejected the {Stage} review of message {Id} on {Machine}",
            userName, ReviewStageText.Format(item.Stage), item.Content.Id, item.Machine);
        await _dispatcher.DispatchAsync(notice.Id, cancellationToken);
        await _dispatcher.FlushReceiptsAsync(item.Content.From.Machine, cancellationToken);
        return new ReviewResult(ReviewOutcome.Done);
    }

    private ReviewItem? Find(string userName, string itemId, string? machine)
    {
        // The machine of an item never changes, therefore checking it before the decision is sufficient.
        ReviewItem? item = _store.FindReviewItem(itemId, userName);
        return item is not null && (machine is null || item.Machine == machine) ? item : null;
    }
}
