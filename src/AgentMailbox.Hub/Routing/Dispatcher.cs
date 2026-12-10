using System.Collections.Concurrent;

using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Hub.Routing;

/// <summary>
/// Forwards stored deliveries and receipts to connected machines.
/// </summary>
/// <remarks>
/// The dispatcher sends only state that is already stored. A frame that cannot be sent is sent again
/// from the store when the machine reconnects, see <see cref="MessageRouter.RunSessionAsync"/>.
/// </remarks>
internal sealed class Dispatcher
{
    private readonly HubStore _store;
    private readonly ConnectionRegistry _registry;
    private readonly ILogger<Dispatcher> _logger;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _receiptLocks = new(StringComparer.Ordinal);

    /// <summary>
    /// Initializes a dispatcher.
    /// </summary>
    public Dispatcher(HubStore store, ConnectionRegistry registry, ILogger<Dispatcher> logger)
    {
        _store = store;
        _registry = registry;
        _logger = logger;
    }

    /// <summary>
    /// Sends every routed copy of a message to its machine.
    /// </summary>
    public async Task DispatchAsync(string messageId, CancellationToken cancellationToken)
    {
        foreach ((string machine, MailMessage copy) in _store.RoutedCopies(messageId))
        {
            await TrySendAsync(machine, new MessageDeliverFrame(copy), cancellationToken);
        }
    }

    /// <summary>
    /// Sends the delivery states that changed since they were last reported to <paramref name="senderMachineId"/>.
    /// </summary>
    /// <remarks>
    /// Calls for one machine are serialized. Otherwise a call that read an older state could send it after
    /// a call that read a newer state, and the sender would keep the older state until it reconnects.
    /// </remarks>
    public async Task FlushReceiptsAsync(string senderMachineId, CancellationToken cancellationToken)
    {
        if (senderMachineId == ProtocolConstants.HubMachineId)
        {
            return;
        }

        SemaphoreSlim gate = _receiptLocks.GetOrAdd(senderMachineId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            foreach (Storage.PendingReceipt receipt in _store.PendingReceipts(senderMachineId))
            {
                if (!await TrySendAsync(senderMachineId, new MessageReceiptFrame(receipt.MessageId, receipt.Recipient, receipt.Status), cancellationToken))
                {
                    return;
                }

                _store.MarkNotified(receipt.MessageId, receipt.Recipient, receipt.Status);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// Sends <paramref name="frame"/> to <paramref name="machineId"/> if the machine is connected.
    /// </summary>
    /// <returns>Whether the frame was sent.</returns>
    public async Task<bool> TrySendAsync(string machineId, Frame frame, CancellationToken cancellationToken)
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
        catch (Exception ex) when (ex is FrameChannelException or ObjectDisposedException or OperationCanceledException)
        {
            _logger.LogInformation("Could not forward to {Machine}: {Reason}", machineId, ex.Message);
            return false;
        }
    }
}
