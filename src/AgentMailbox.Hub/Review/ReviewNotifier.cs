using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Sends <see cref="ReviewNotifyFrame"/> to a connected daemon when the number of pending review items of its machine increases, see <c>docs/Design.md</c> section 7.3.
/// </summary>
/// <remarks>
/// The notifier compares the counts at a fixed interval instead of observing every place that creates an item,
/// therefore items from messages, file writes and approvals of an earlier stage are all covered. A new session
/// starts at zero, therefore a daemon that connects while items are pending receives one notification.
/// </remarks>
internal sealed class ReviewNotifier : BackgroundService
{
    private readonly HubStore _store;
    private readonly ConnectionRegistry _registry;
    private readonly HubOptions _options;
    private readonly ILogger<ReviewNotifier> _logger;
    private readonly Dictionary<HubSession, int> _sent = new(ReferenceEqualityComparer.Instance);

    public ReviewNotifier(HubStore store, ConnectionRegistry registry, HubOptions options, ILogger<ReviewNotifier> logger)
    {
        _store = store;
        _registry = registry;
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_options.ReviewNotifyIntervalOrDefault);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await NotifyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Compares the pending counts with the counts last sent and notifies the sessions whose count increased.
    /// </summary>
    internal async Task NotifyAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<HubSession> sessions = _registry.Sessions();
        foreach (HubSession gone in _sent.Keys.Where(session => !sessions.Contains(session)).ToList())
        {
            _sent.Remove(gone);
        }

        if (sessions.Count == 0)
        {
            return;
        }

        IReadOnlyDictionary<string, int> counts = _store.PendingReviewCounts();
        foreach (HubSession session in sessions)
        {
            int pending = counts.GetValueOrDefault(session.MachineId);
            int sent = _sent.GetValueOrDefault(session);
            _sent[session] = pending;
            if (pending <= sent)
            {
                continue;
            }

            try
            {
                await session.Channel.SendAsync(new ReviewNotifyFrame(pending), cancellationToken);
            }
            catch (FrameChannelException ex)
            {
                _logger.LogInformation("Could not notify {Machine} of pending review items: {Reason}", session.MachineId, ex.Message);
            }
        }
    }
}
