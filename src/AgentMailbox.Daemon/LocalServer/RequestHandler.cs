using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Daemon.Files;
using AgentMailbox.Daemon.HubConnection;
using AgentMailbox.Daemon.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Daemon.LocalServer;

/// <summary>
/// Answers the requests that the CLI sends over the local socket.
/// </summary>
internal sealed class RequestHandler
{
    private readonly DaemonConfig _config;
    private readonly DaemonStore _store;
    private readonly HubClient _hub;
    private readonly FileService _files;

    /// <summary>
    /// Initializes a handler.
    /// </summary>
    public RequestHandler(DaemonConfig config, DaemonStore store, HubClient hub, FileService files)
    {
        _config = config;
        _store = store;
        _hub = hub;
        _files = files;
    }

    /// <summary>
    /// Returns the response to <paramref name="request"/>.
    /// </summary>
    public async Task<LocalResponse> HandleAsync(LocalRequest request, CancellationToken cancellationToken)
    {
        string? agent = request switch
        {
            SendRequest r => r.Agent,
            InboxRequest r => r.Agent,
            ReadRequest r => r.Agent,
            SentRequest r => r.Agent,
            FileRequest r => r.Agent,
            _ => null,
        };
        if (agent is not null && !Identifier.IsValid(agent))
        {
            return new ErrorResponse(ErrorCodes.MissingAgent,
                $"Invalid agent name '{agent}'. Set {ProtocolConstants.AgentEnvironmentVariable} or pass --as.");
        }

        return request switch
        {
            SendRequest r => await SendAsync(r, cancellationToken),
            InboxRequest r => new InboxResponse(_store.Inbox(r.Agent, r.IncludeRead)),
            ReadRequest r => await ReadAsync(r, cancellationToken),
            SentRequest r => new SentResponse(_store.Sent(r.Agent, Math.Clamp(r.Limit, 1, 500))),
            StatusRequest => new StatusResponse(_config.MachineId, _config.HubUri.ToString(), _hub.IsConnected, _store.QueuedCount()),
            ReviewListRequest r => await ReviewListAsync(r, cancellationToken),
            ReviewActionRequest r => await ReviewActionAsync(r, cancellationToken),
            FileRequest r => await FileAsync(r, cancellationToken),
            _ => new ErrorResponse(ErrorCodes.InvalidRequest, $"Unsupported request {request.GetType().Name}."),
        };
    }

    private async Task<LocalResponse> SendAsync(SendRequest request, CancellationToken cancellationToken)
    {
        var invalid = new List<string>();
        List<AgentAddress> to = ParseAddresses(request.To, invalid);
        List<AgentAddress> cc = ParseAddresses(request.Cc, invalid);
        if (invalid.Count > 0)
        {
            return new ErrorResponse(ErrorCodes.InvalidRequest, $"Invalid recipient address: {string.Join(", ", invalid)}. Use agent@machine.");
        }

        var from = new AgentAddress(request.Agent, _config.MachineId);
        cc.RemoveAll(address => address == from);

        string id = MessageId.New();
        string thread = id;
        if (request.InReplyTo is not null)
        {
            if (!MessageId.IsValid(request.InReplyTo))
            {
                return new ErrorResponse(ErrorCodes.InvalidRequest, $"Invalid message identifier '{request.InReplyTo}'.");
            }

            thread = _store.FindThread(request.InReplyTo) ?? request.InReplyTo;
        }

        var message = new MailMessage
        {
            Id = id,
            Thread = thread,
            InReplyTo = request.InReplyTo,
            From = from,
            To = to,
            Cc = cc,
            Kind = request.Kind,
            Subject = request.Subject.Trim(),
            Body = request.Body,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        string? violation = MessageValidator.Validate(message);
        if (violation is not null)
        {
            return new ErrorResponse(ErrorCodes.InvalidRequest, violation);
        }

        _store.QueueOutgoing(message);
        await _hub.TrySubmitAsync(message, cancellationToken);
        return new SendResponse(message.Id, DeliveryStatus.Queued);
    }

    private async Task<LocalResponse> ReadAsync(ReadRequest request, CancellationToken cancellationToken)
    {
        (MailMessage Message, bool NewlyRead)? result = _store.Read(request.Agent, request.MessageId);
        if (result is not { } found)
        {
            return new ErrorResponse(ErrorCodes.NotFound, $"Message {request.MessageId} is not in the mailbox of {request.Agent}.");
        }

        if (found.NewlyRead)
        {
            await _hub.TryReportReadAsync(found.Message.Id, request.Agent, cancellationToken);
        }

        return new ReadResponse(found.Message);
    }

    private async Task<LocalResponse> ReviewListAsync(ReviewListRequest request, CancellationToken cancellationToken)
    {
        if (CheckCredentials(request.User, request.Password) is { } invalid)
        {
            return invalid;
        }

        string requestId = Guid.NewGuid().ToString("N");
        ReviewResponseFrame? response = await _hub.RequestReviewAsync(requestId, new ReviewListFrame(requestId, request.User, request.Password), cancellationToken);
        return response switch
        {
            null => HubUnavailable(),
            { Error: string error } => new ErrorResponse(error, response.Detail ?? error),
            _ => new ReviewListResponse(response.Entries ?? []),
        };
    }

    private async Task<LocalResponse> ReviewActionAsync(ReviewActionRequest request, CancellationToken cancellationToken)
    {
        if (CheckCredentials(request.User, request.Password) is { } invalid)
        {
            return invalid;
        }

        if (!MessageId.IsValid(request.ItemId))
        {
            return new ErrorResponse(ErrorCodes.InvalidRequest, $"Invalid review item identifier '{request.ItemId}'.");
        }

        // The daemon forwards the request unchanged. The hub authenticates the owner and applies the decision.
        string requestId = Guid.NewGuid().ToString("N");
        var frame = new ReviewActionFrame(requestId, request.User, request.Password, request.ItemId, request.Action,
            request.Subject, request.Body, request.Comment);
        ReviewResponseFrame? response = await _hub.RequestReviewAsync(requestId, frame, cancellationToken);
        return response switch
        {
            null => HubUnavailable(),
            { Error: string error } => new ErrorResponse(error, response.Detail ?? error),
            _ => new ReviewActionResponse(request.ItemId, request.Action),
        };
    }

    /// <summary>
    /// Performs a file operation on this machine, or forwards it to another machine through the hub.
    /// </summary>
    /// <remarks>
    /// An operation on this machine does not pass through the hub, therefore it works while the hub
    /// is unreachable. It is subject to the same root permissions and audit as a remote request, with
    /// this machine as the requesting machine, see <c>docs/FileTool.md</c> section 7.
    /// </remarks>
    private async Task<LocalResponse> FileAsync(FileRequest request, CancellationToken cancellationToken)
    {
        if (request.Machine == _config.MachineId)
        {
            FileOutcome outcome = await _files.ExecuteAsync(_config.MachineId, request.Agent, request.Query, cancellationToken);
            return outcome.Result is { } result
                ? new FileResponse(result)
                : new ErrorResponse(outcome.Error ?? ErrorCodes.Internal, outcome.Detail ?? "The operation failed.");
        }

        if (!Identifier.IsValid(request.Machine))
        {
            return new ErrorResponse(ErrorCodes.InvalidRequest, $"Invalid machine identifier '{request.Machine}'.");
        }

        var frame = new FileRequestFrame(Guid.NewGuid().ToString("N"), request.Agent, request.Machine, request.Query);
        FileResponseFrame? response = await _hub.RequestFileAsync(frame, cancellationToken);
        return response switch
        {
            null => new ErrorResponse(ErrorCodes.HubUnavailable, "The hub is not connected or did not answer. Files of other machines require a connection to the hub."),
            { Error: string error } => new ErrorResponse(error, response.Detail ?? error),
            { Result: { } result } => new FileResponse(result),
            _ => new ErrorResponse(ErrorCodes.Internal, "The response contains neither a result nor an error."),
        };
    }

    private static ErrorResponse? CheckCredentials(string user, string password)
    {
        if (!Identifier.IsValid(user))
        {
            return new ErrorResponse(ErrorCodes.InvalidRequest, $"Invalid user name '{user}'.");
        }

        if (password.Length == 0 || password.Length > ProtocolConstants.MaxPasswordLength)
        {
            return new ErrorResponse(ErrorCodes.InvalidRequest, $"The password must have 1 to {ProtocolConstants.MaxPasswordLength} characters.");
        }

        return null;
    }

    private static ErrorResponse HubUnavailable() =>
        new(ErrorCodes.HubUnavailable, "The hub is not connected or did not answer. Review requires a connection to the hub.");

    private static List<AgentAddress> ParseAddresses(IEnumerable<string> texts, List<string> invalid)
    {
        var addresses = new List<AgentAddress>();
        foreach (string text in texts)
        {
            if (AgentAddress.TryParse(text.Trim()) is { } address)
            {
                addresses.Add(address);
            }
            else
            {
                invalid.Add(text);
            }
        }

        return addresses;
    }
}
