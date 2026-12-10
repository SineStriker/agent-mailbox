using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Daemon.Files;
using AgentMailbox.Daemon.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Daemon.HubConnection;

/// <summary>
/// Maintains the WebSocket connection to the hub and exchanges frames with it.
/// </summary>
/// <remarks>
/// The client reconnects with exponential backoff. After each connection it resubmits queued
/// messages and unreported read states, because frames sent before a disconnection may be lost.
/// The hub treats repeated submissions as idempotent.
/// </remarks>
internal sealed class HubClient
{
    private static readonly TimeSpan MinBackoff = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The time to wait for the answer to a review request.
    /// </summary>
    private static readonly TimeSpan ReviewTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// The time to wait for the answer to a file request. It exceeds the timeout of the hub, therefore
    /// the hub reports a target that does not answer before the daemon gives up.
    /// </summary>
    private static readonly TimeSpan FileTimeout = TimeSpan.FromSeconds(60);

    private readonly DaemonConfig _config;
    private readonly DaemonStore _store;
    private readonly FileService _files;
    private readonly DaemonLog _log;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<Frame?>> _requests = new(StringComparer.Ordinal);
    private readonly HubConnector _connector;
    private volatile FrameChannel? _channel;

    /// <summary>
    /// Initializes a client. The client connects when <see cref="RunAsync"/> is called.
    /// </summary>
    public HubClient(DaemonConfig config, DaemonStore store, FileService files, DaemonLog log)
    {
        _connector = HubConnector.Create(config, log);
        _config = config;
        _store = store;
        _files = files;
        _log = log;
    }

    /// <summary>
    /// Raised after a received message is stored in at least one new inbox entry, with the agents whose inbox received it.
    /// </summary>
    /// <remarks>
    /// The handler receives no message content, because the wake service that handles it passes no content to wake commands.
    /// </remarks>
    public event Action<IReadOnlyList<string>>? MessageReceived;

    /// <summary>
    /// Raised with the number of pending review items of the machine when the hub reports that the number increased.
    /// </summary>
    public event Action<int>? ReviewPending;

    /// <summary>
    /// Returns whether the client is connected and authenticated.
    /// </summary>
    public bool IsConnected => _channel is not null;

    /// <summary>
    /// Connects and reconnects to the hub until <paramref name="cancellationToken"/> is canceled.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        TimeSpan backoff = MinBackoff;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                bool authenticated = await ConnectOnceAsync(cancellationToken);
                if (authenticated)
                {
                    backoff = MinBackoff;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is WebSocketException or IOException or InvalidDataException or UnauthorizedAccessException or HttpRequestException)
            {
                _log.Warn($"Hub connection failed: {ex.Message}");
            }
            finally
            {
                _channel = null;
                CancelRequests();
            }

            try
            {
                await Task.Delay(backoff, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
        }
    }

    /// <summary>
    /// Submits <paramref name="message"/> if connected. A message that cannot be sent stays queued and is resubmitted after the next connection.
    /// </summary>
    public Task TrySubmitAsync(MailMessage message, CancellationToken cancellationToken) =>
        TrySendAsync(new MessageSendFrame(message), cancellationToken);

    /// <summary>
    /// Reports a read state if connected.
    /// </summary>
    public async Task TryReportReadAsync(string messageId, string agent, CancellationToken cancellationToken)
    {
        if (await TrySendAsync(new MessageAckFrame(messageId, DeliveryStatus.Read, agent), cancellationToken))
        {
            _store.MarkReadReported(messageId, agent);
        }
    }

    /// <summary>
    /// Sends a review request and waits for the answer of the hub.
    /// </summary>
    /// <param name="requestId">The request identifier carried by <paramref name="frame"/>.</param>
    /// <param name="frame">A <see cref="ReviewListFrame"/> or <see cref="ReviewActionFrame"/>.</param>
    /// <param name="cancellationToken">Cancels waiting.</param>
    /// <returns>The answer, or <see langword="null"/> if the daemon is not connected, the connection ends or the hub does not answer in time.</returns>
    public async Task<ReviewResponseFrame?> RequestReviewAsync(string requestId, Frame frame, CancellationToken cancellationToken) =>
        await RequestAsync(requestId, frame, ReviewTimeout, cancellationToken) as ReviewResponseFrame;

    /// <summary>
    /// Sends a file request to another machine through the hub and waits for the answer.
    /// </summary>
    /// <returns>The answer, or <see langword="null"/> if the daemon is not connected, the connection ends or no answer arrives in time.</returns>
    public async Task<FileResponseFrame?> RequestFileAsync(FileRequestFrame frame, CancellationToken cancellationToken) =>
        await RequestAsync(frame.RequestId, frame, FileTimeout, cancellationToken) as FileResponseFrame;

    /// <summary>
    /// Requests the machines that this machine may see.
    /// </summary>
    /// <returns>The answer, or <see langword="null"/> if the daemon is not connected, the connection ends or no answer arrives in time.</returns>
    public async Task<DirectoryResponseFrame?> RequestDirectoryAsync(CancellationToken cancellationToken)
    {
        string requestId = Guid.NewGuid().ToString("N");
        return await RequestAsync(requestId, new DirectoryListFrame(requestId), ReviewTimeout, cancellationToken) as DirectoryResponseFrame;
    }

    /// <summary>
    /// Reports the current information about the machine after a profile or a wake registration changed.
    /// </summary>
    /// <remarks>
    /// A report that cannot be sent is not repeated, because the daemon reports again after each connection.
    /// </remarks>
    public Task ReportInfoAsync(CancellationToken cancellationToken) =>
        TrySendAsync(new MachineInfoFrame(MachineInfoBuilder.Build(_config, _store)), cancellationToken);

    private async Task<Frame?> RequestAsync(string requestId, Frame frame, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<Frame?>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_requests.TryAdd(requestId, completion))
        {
            throw new InvalidOperationException($"Duplicate request {requestId}.");
        }

        try
        {
            if (!await TrySendAsync(frame, cancellationToken))
            {
                return null;
            }

            return await completion.Task.WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            _requests.TryRemove(requestId, out _);
        }
    }

    /// <summary>
    /// Connects once and handles frames until the connection ends.
    /// </summary>
    /// <returns>Whether the hub authenticated the daemon.</returns>
    private async Task<bool> ConnectOnceAsync(CancellationToken cancellationToken)
    {
        await using FrameChannel channel = await _connector.ConnectAsync(cancellationToken);
        Frame? first = await channel.ReceiveAsync(cancellationToken);
        if (first is ErrorFrame rejected)
        {
            throw new InvalidDataException($"The hub rejected the connection: {rejected.Code}: {rejected.Detail}");
        }

        if (first is not HelloFrame hello)
        {
            throw new InvalidDataException("The hub did not send a hello frame.");
        }

        if (hello.MachineId != _config.MachineId)
        {
            // Continuing would make every submission fail with sender_mismatch.
            throw new InvalidDataException($"The hub authenticated this daemon as machine '{hello.MachineId}', but machine_id is '{_config.MachineId}'.");
        }

        _channel = channel;
        _log.Info($"Connected to {_connector.Description} as {_config.MachineId}");
        await channel.SendAsync(new MachineInfoFrame(MachineInfoBuilder.Build(_config, _store)), cancellationToken);

        foreach (MailMessage message in _store.QueuedOutgoing())
        {
            await channel.SendAsync(new MessageSendFrame(message), cancellationToken);
        }

        foreach ((string messageId, string agent) in _store.UnreportedReads())
        {
            await channel.SendAsync(new MessageAckFrame(messageId, DeliveryStatus.Read, agent), cancellationToken);
            _store.MarkReadReported(messageId, agent);
        }

        while (await channel.ReceiveAsync(cancellationToken) is Frame frame)
        {
            await HandleAsync(channel, frame, cancellationToken);
        }

        _log.Info("The hub closed the connection");
        return true;
    }

    private async Task HandleAsync(FrameChannel channel, Frame frame, CancellationToken cancellationToken)
    {
        switch (frame)
        {
            case MessageSubmittedFrame submitted:
                _store.MarkSubmitted(submitted.MessageId);
                break;

            case ErrorFrame { MessageId: string messageId } error:
                _log.Warn($"The hub rejected message {messageId}: {error.Code}: {error.Detail}");
                _store.MarkFailed(messageId, $"{error.Code}: {error.Detail}");
                break;

            case ErrorFrame error:
                _log.Warn($"The hub reported an error: {error.Code}: {error.Detail}");
                break;

            case MessageDeliverFrame deliver:
                await HandleDeliveryAsync(channel, deliver.Message, cancellationToken);
                break;

            case MessageReceiptFrame receipt:
                _store.UpdateReceipt(receipt.MessageId, receipt.Recipient, receipt.Status);
                break;

            case ReviewResponseFrame response:
                Complete(response.RequestId, response);
                break;

            case FileResponseFrame response:
                Complete(response.RequestId, response);
                break;

            case DirectoryResponseFrame response:
                Complete(response.RequestId, response);
                break;

            case ReviewNotifyFrame notify:
                ReviewPending?.Invoke(notify.Pending);
                break;

            case FileRequestFrame request:
                // The operation runs in the background, therefore a slow search does not delay other frames.
                _ = HandleFileRequestAsync(channel, request, cancellationToken);
                break;

            default:
                _log.Warn($"Ignored unexpected frame {frame.GetType().Name}");
                break;
        }
    }

    private async Task HandleDeliveryAsync(FrameChannel channel, MailMessage message, CancellationToken cancellationToken)
    {
        string[] agents = message.AllRecipients()
            .Where(r => r.Machine == _config.MachineId)
            .Select(r => r.Agent)
            .ToArray();
        if (agents.Length == 0)
        {
            _log.Warn($"Ignored message {message.Id} without a recipient on this machine");
            return;
        }

        IReadOnlyList<string> added = _store.StoreIncoming(message, agents);
        if (added.Count > 0)
        {
            _log.Info($"Received message {message.Id} from {message.From}");
            MessageReceived?.Invoke(added);
        }

        // A repeated delivery is acknowledged again because the previous acknowledgement may have been lost.
        await channel.SendAsync(new MessageAckFrame(message.Id, DeliveryStatus.Delivered), cancellationToken);
    }

    private void Complete(string requestId, Frame response)
    {
        if (_requests.TryGetValue(requestId, out TaskCompletionSource<Frame?>? completion))
        {
            completion.TrySetResult(response);
        }
    }

    /// <summary>
    /// Performs a file request of another machine and sends the answer to the hub.
    /// </summary>
    /// <remarks>
    /// The hub sets <see cref="FileRequestFrame.Source"/> from the authenticated session of the
    /// requesting machine. A request without it is rejected, because the permission check requires it.
    /// </remarks>
    private async Task HandleFileRequestAsync(FrameChannel channel, FileRequestFrame request, CancellationToken cancellationToken)
    {
        try
        {
            FileResponseFrame response;
            if (request.Source is null)
            {
                response = new FileResponseFrame(request.RequestId, ErrorCodes.InvalidRequest, "The hub did not name the requesting machine.");
            }
            else
            {
                FileOutcome outcome = await _files.ExecuteAsync(request.Source, request.Agent, request.Query, cancellationToken, request.WriteId);
                response = new FileResponseFrame(request.RequestId, outcome.Error, outcome.Detail, outcome.Result);
            }

            await channel.SendAsync(response, cancellationToken);
        }
        catch (Exception ex) when (ex is FrameChannelException or ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            _log.Warn($"Could not answer file request {request.RequestId}: {ex.Message}");
        }
    }

    private void CancelRequests()
    {
        foreach (TaskCompletionSource<Frame?> completion in _requests.Values)
        {
            completion.TrySetResult(null);
        }
    }

    private async Task<bool> TrySendAsync(Frame frame, CancellationToken cancellationToken)
    {
        FrameChannel? channel = _channel;
        if (channel is null)
        {
            return false;
        }

        try
        {
            await channel.SendAsync(frame, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is FrameChannelException or ObjectDisposedException or InvalidOperationException)
        {
            return false;
        }
    }
}
