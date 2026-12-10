using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Answers the review frames that a daemon forwards from the terminal review commands.
/// </summary>
/// <remarks>
/// Every frame carries the password of the owner and is authenticated on its own, because the
/// terminal review commands keep no session, see <c>docs/Review.md</c> section 7. A frame applies
/// only to the review items of the machine whose daemon sent it.
/// </remarks>
internal sealed class ReviewFrameHandler
{
    private readonly PasswordAuthenticator _authenticator;
    private readonly ReviewService _review;
    private readonly ILogger<ReviewFrameHandler> _logger;

    /// <summary>
    /// Initializes a handler.
    /// </summary>
    public ReviewFrameHandler(PasswordAuthenticator authenticator, ReviewService review, ILogger<ReviewFrameHandler> logger)
    {
        _authenticator = authenticator;
        _review = review;
        _logger = logger;
    }

    /// <summary>
    /// Answers a <see cref="ReviewListFrame"/>.
    /// </summary>
    public async Task HandleAsync(HubSession session, ReviewListFrame frame, CancellationToken cancellationToken)
    {
        ReviewResponseFrame response = Authenticate(session, frame.RequestId, frame.User, frame.Password)
            ?? new ReviewResponseFrame(frame.RequestId, Entries: _review.ListPending(frame.User, session.MachineId)
                .Select(item => new ReviewEntry(item.Id, item.Stage, item.Machine, item.Content, item.CreatedAt))
                .ToList());
        await session.Channel.SendAsync(response, cancellationToken);
    }

    /// <summary>
    /// Answers a <see cref="ReviewActionFrame"/>.
    /// </summary>
    public async Task HandleAsync(HubSession session, ReviewActionFrame frame, CancellationToken cancellationToken)
    {
        ReviewResponseFrame response = Authenticate(session, frame.RequestId, frame.User, frame.Password)
            ?? await ApplyAsync(session, frame, cancellationToken);
        await session.Channel.SendAsync(response, cancellationToken);
    }

    private async Task<ReviewResponseFrame> ApplyAsync(HubSession session, ReviewActionFrame frame, CancellationToken cancellationToken)
    {
        if (frame.Action == ReviewAction.Reject && (frame.Subject is not null || frame.Body is not null))
        {
            return new ReviewResponseFrame(frame.RequestId, ErrorCodes.InvalidRequest, "A rejection cannot edit the message.");
        }

        if (frame.Action == ReviewAction.Approve && frame.Comment is not null)
        {
            return new ReviewResponseFrame(frame.RequestId, ErrorCodes.InvalidRequest, "An approval takes no comment.");
        }

        MessageEdit? edit = frame.Subject is null && frame.Body is null ? null : new MessageEdit(frame.Subject, frame.Body);
        ReviewResult result = frame.Action == ReviewAction.Approve
            ? await _review.ApproveAsync(frame.User, frame.ItemId, edit, cancellationToken, session.MachineId)
            : await _review.RejectAsync(frame.User, frame.ItemId, frame.Comment ?? "", cancellationToken, session.MachineId);

        return result.Outcome switch
        {
            ReviewOutcome.Done => new ReviewResponseFrame(frame.RequestId),
            ReviewOutcome.NotFound => new ReviewResponseFrame(frame.RequestId, ErrorCodes.NotFound,
                $"Review item {frame.ItemId} is not pending on machine {session.MachineId} for user {frame.User}."),
            ReviewOutcome.AlreadyDecided => new ReviewResponseFrame(frame.RequestId, ErrorCodes.AlreadyDecided,
                $"Review item {frame.ItemId} was already decided."),
            _ => new ReviewResponseFrame(frame.RequestId, ErrorCodes.InvalidRequest, result.Detail),
        };
    }

    /// <summary>
    /// Returns the error response if the credentials are rejected, or <see langword="null"/> if they are accepted.
    /// </summary>
    private ReviewResponseFrame? Authenticate(HubSession session, string requestId, string user, string password)
    {
        switch (_authenticator.Check(user, password))
        {
            case LoginOutcome.Success:
                return null;

            case LoginOutcome.Locked:
                _logger.LogWarning("Rejected review login of {User} from {Machine}: locked", user, session.MachineId);
                return new ReviewResponseFrame(requestId, ErrorCodes.RateLimited,
                    $"Too many failed logins. Try again in {PasswordAuthenticator.LockDuration.TotalMinutes:0} minute(s).");

            default:
                _logger.LogWarning("Rejected review login of {User} from {Machine}: wrong user name or password", user, session.MachineId);
                return new ReviewResponseFrame(requestId, ErrorCodes.Unauthorized, "Wrong user name or password.");
        }
    }
}
