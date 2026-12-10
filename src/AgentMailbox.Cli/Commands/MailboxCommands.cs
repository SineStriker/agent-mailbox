using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;

using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Implements the commands of <c>mailbox</c>.
/// </summary>
internal sealed class MailboxCommands
{
    /// <summary>
    /// The help text.
    /// </summary>
    public const string Usage = """
        Usage:
          mailbox send --to <agent@machine> [--to ...] [--cc ...] --subject <text>
                       [--kind message|task|result|question] [--body <text> | --body-file <file|->]
          mailbox inbox [--all]
          mailbox read <message-id>
          mailbox reply <message-id> [--all] [--kind <kind>] [--subject <text>] [--body <text> | --body-file <file|->]
          mailbox sent [--limit <n>]
          mailbox status

        Global options:
          --as <agent>      Agent name. Default: $MAILBOX_AGENT
          --socket <path>   Daemon socket. Default: $MAILBOX_SOCKET or $XDG_RUNTIME_DIR/agent-mailbox/mailbox.sock
          --json            Print the daemon response as JSON

        Exit codes: 0 success, 1 rejected request, 2 usage error, 3 daemon unreachable.
        """;

    private const int ExitRejected = 1;
    private const int ExitUsage = 2;
    private const int ExitUnreachable = 3;

    private static readonly HashSet<string> Options = ["--as", "--socket", "--to", "--cc", "--kind", "--subject", "--body", "--body-file", "--limit"];
    private static readonly HashSet<string> Flags = ["--all", "--json", "--help", "-h"];

    private readonly TextWriter _out;
    private readonly TextWriter _error;
    private readonly TextReader _in;

    /// <summary>
    /// Initializes the commands with the standard streams.
    /// </summary>
    public MailboxCommands(TextWriter output, TextWriter error, TextReader input)
    {
        _out = output;
        _error = error;
        _in = input;
    }

    /// <summary>
    /// Runs the command in <paramref name="args"/>.
    /// </summary>
    /// <returns>The process exit code.</returns>
    public async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var parsed = new CliArguments(args, Options, Flags);
        if (parsed.Has("--help") || parsed.Has("-h") || parsed.Positional.Count == 0)
        {
            _out.WriteLine(Usage);
            return parsed.Positional.Count == 0 && !parsed.Has("--help") && !parsed.Has("-h") ? ExitUsage : 0;
        }

        if (parsed.Error is not null)
        {
            return UsageError(parsed.Error);
        }

        string command = parsed.Positional[0];
        string? agent = parsed.Value("--as") ?? Environment.GetEnvironmentVariable(ProtocolConstants.AgentEnvironmentVariable);
        bool needsAgent = command is not "status";
        if (needsAgent && string.IsNullOrEmpty(agent))
        {
            return UsageError($"The agent name is missing. Set {ProtocolConstants.AgentEnvironmentVariable} or pass --as.");
        }

        string socketPath = parsed.Value("--socket") ?? LocalSocket.ResolvePath();
        LocalClient client;
        try
        {
            client = await LocalClient.ConnectAsync(socketPath, cancellationToken);
        }
        catch (SocketException ex)
        {
            _error.WriteLine($"mailbox: cannot connect to the daemon at {socketPath}: {ex.Message}");
            _error.WriteLine($"Check that mailboxd is running, or set {ProtocolConstants.SocketEnvironmentVariable} to its socket.");
            return ExitUnreachable;
        }

        await using (client)
        {
            return command switch
            {
                "send" => await SendAsync(client, parsed, agent!, cancellationToken),
                "inbox" => await ExecuteAsync(client, new InboxRequest(agent!, parsed.Has("--all")), parsed, cancellationToken),
                "read" when parsed.Positional.Count == 2 => await ExecuteAsync(client, new ReadRequest(agent!, parsed.Positional[1]), parsed, cancellationToken),
                "reply" when parsed.Positional.Count == 2 => await ReplyAsync(client, parsed, agent!, parsed.Positional[1], cancellationToken),
                "sent" => await SentAsync(client, parsed, agent!, cancellationToken),
                "status" => await ExecuteAsync(client, new StatusRequest(), parsed, cancellationToken),
                _ => UsageError($"Unknown command or wrong number of arguments: {string.Join(' ', parsed.Positional)}"),
            };
        }
    }

    private async Task<int> SendAsync(LocalClient client, CliArguments parsed, string agent, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> to = parsed.Values("--to");
        string? subject = parsed.Value("--subject");
        if (to.Count == 0 || subject is null)
        {
            return UsageError("send requires --to and --subject.");
        }

        MessageKind? kind = ParseKind(parsed.Value("--kind") ?? "message");
        string? body = await ReadBodyAsync(parsed, cancellationToken);
        if (kind is null || body is null)
        {
            return ExitUsage;
        }

        var request = new SendRequest(agent, to, parsed.Values("--cc"), kind.Value, subject, body);
        return await ExecuteAsync(client, request, parsed, cancellationToken);
    }

    private async Task<int> ReplyAsync(LocalClient client, CliArguments parsed, string agent, string messageId, CancellationToken cancellationToken)
    {
        LocalResponse original = await client.SendAsync(new ReadRequest(agent, messageId), cancellationToken);
        if (original is not ReadResponse { Message: MailMessage message })
        {
            return Print(original, parsed);
        }

        MessageKind? kind = ParseKind(parsed.Value("--kind") ?? (message.Kind == MessageKind.Task ? "result" : "message"));
        string? body = await ReadBodyAsync(parsed, cancellationToken);
        if (kind is null || body is null)
        {
            return ExitUsage;
        }

        // The daemon removes the replying agent from the secondary recipients.
        var to = new List<string> { message.From.ToString() };
        List<string> cc = parsed.Has("--all")
            ? message.AllRecipients().Where(r => r != message.From).Select(r => r.ToString()).ToList()
            : [];

        string subject = parsed.Value("--subject")
            ?? (message.Subject.StartsWith("Re: ", StringComparison.Ordinal) ? message.Subject : $"Re: {message.Subject}");
        if (subject.Length > ProtocolConstants.MaxSubjectLength)
        {
            subject = subject[..ProtocolConstants.MaxSubjectLength];
        }

        var request = new SendRequest(agent, to, cc, kind.Value, subject, body, message.Id);
        return await ExecuteAsync(client, request, parsed, cancellationToken);
    }

    private async Task<int> SentAsync(LocalClient client, CliArguments parsed, string agent, CancellationToken cancellationToken)
    {
        int limit = 20;
        string? limitText = parsed.Value("--limit");
        if (limitText is not null && !int.TryParse(limitText, NumberStyles.None, CultureInfo.InvariantCulture, out limit))
        {
            return UsageError($"Invalid --limit '{limitText}'.");
        }

        return await ExecuteAsync(client, new SentRequest(agent, limit), parsed, cancellationToken);
    }

    private async Task<int> ExecuteAsync(LocalClient client, LocalRequest request, CliArguments parsed, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(request, cancellationToken);
        return Print(response, parsed);
    }

    private int Print(LocalResponse response, CliArguments parsed)
    {
        if (parsed.Has("--json"))
        {
            _out.WriteLine(JsonSerializer.Serialize(response, ProtocolJsonContext.Default.LocalResponse));
            return response is ErrorResponse ? ExitRejected : 0;
        }

        switch (response)
        {
            case ErrorResponse error:
                _error.WriteLine($"mailbox: {error.Code}: {error.Detail}");
                return ExitRejected;

            case SendResponse sent:
                _out.WriteLine(sent.MessageId);
                break;

            case InboxResponse inbox:
                if (inbox.Entries.Count == 0)
                {
                    _out.WriteLine("No messages.");
                }

                foreach (InboxEntry entry in inbox.Entries)
                {
                    _out.WriteLine($"{entry.MessageId} {(entry.Read ? ' ' : '*')} {KindText(entry.Kind),-8} {entry.From,-24} {Date(entry.CreatedAt)}  {entry.Subject}");
                }

                break;

            case ReadResponse read:
                PrintMessage(read.Message);
                break;

            case SentResponse sentList:
                if (sentList.Entries.Count == 0)
                {
                    _out.WriteLine("No messages.");
                }

                foreach (SentEntry entry in sentList.Entries)
                {
                    string recipients = string.Join(", ", entry.Recipients.Select(r => $"{r.Recipient} {DeliveryStatusText.Format(r.Status)}"));
                    _out.WriteLine($"{entry.MessageId} {DeliveryStatusText.Format(entry.Status),-9} {Date(entry.CreatedAt)}  {entry.Subject}");
                    _out.WriteLine($"    {recipients}");
                    if (entry.Error is not null)
                    {
                        _out.WriteLine($"    error: {entry.Error}");
                    }
                }

                break;

            case StatusResponse status:
                _out.WriteLine($"machine:   {status.MachineId}");
                _out.WriteLine($"hub:       {status.HubUrl}");
                _out.WriteLine($"connected: {(status.Connected ? "yes" : "no")}");
                _out.WriteLine($"queued:    {status.QueuedMessages}");
                break;
        }

        return 0;
    }

    private void PrintMessage(MailMessage message)
    {
        _out.WriteLine($"Id:       {message.Id}");
        _out.WriteLine($"Thread:   {message.Thread}");
        if (message.InReplyTo is not null)
        {
            _out.WriteLine($"Reply-To: {message.InReplyTo}");
        }

        _out.WriteLine($"From:     {message.From}");
        _out.WriteLine($"To:       {string.Join(", ", message.To)}");
        if (message.Cc.Count > 0)
        {
            _out.WriteLine($"Cc:       {string.Join(", ", message.Cc)}");
        }

        _out.WriteLine($"Kind:     {KindText(message.Kind)}");
        _out.WriteLine($"Date:     {Date(message.CreatedAt)}");
        _out.WriteLine($"Subject:  {message.Subject}");
        _out.WriteLine();
        _out.WriteLine(message.Body);
    }

    private async Task<string?> ReadBodyAsync(CliArguments parsed, CancellationToken cancellationToken)
    {
        string? body = parsed.Value("--body");
        string? bodyFile = parsed.Value("--body-file");
        if (body is not null && bodyFile is not null)
        {
            UsageError("Use either --body or --body-file.");
            return null;
        }

        if (bodyFile is null)
        {
            return body ?? "";
        }

        try
        {
            return bodyFile == "-" ? await _in.ReadToEndAsync(cancellationToken) : await File.ReadAllTextAsync(bodyFile, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UsageError($"Cannot read {bodyFile}: {ex.Message}");
            return null;
        }
    }

    private MessageKind? ParseKind(string text)
    {
        MessageKind? kind = text switch
        {
            "message" => MessageKind.Message,
            "task" => MessageKind.Task,
            "result" => MessageKind.Result,
            "question" => MessageKind.Question,
            _ => null,
        };
        if (kind is null)
        {
            UsageError($"Invalid --kind '{text}'. Use message, task, result or question.");
        }

        return kind;
    }

    private int UsageError(string detail)
    {
        _error.WriteLine($"mailbox: {detail}");
        _error.WriteLine("Run 'mailbox --help' for usage.");
        return ExitUsage;
    }

    private static string KindText(MessageKind kind) => kind switch
    {
        MessageKind.Task => "task",
        MessageKind.Result => "result",
        MessageKind.Question => "question",
        _ => "message",
    };

    private static string Date(DateTimeOffset time) =>
        time.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
