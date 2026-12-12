using System.CommandLine;
using System.CommandLine.Help;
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
internal sealed partial class MailboxCommands
{
    private const int ExitRejected = 1;
    private const int ExitUsage = 2;
    private const int ExitUnreachable = 3;

    private readonly TextWriter _out;
    private readonly TextWriter _error;
    private readonly TextReader _in;
    private readonly ITerminal _terminal;

    /// <summary>
    /// Initializes the commands with the standard streams.
    /// </summary>
    /// <param name="output">The standard output.</param>
    /// <param name="error">The standard error.</param>
    /// <param name="input">The standard input.</param>
    /// <param name="terminal">The source of passwords and the editor. Default: <see cref="ConsoleTerminal"/>.</param>
    public MailboxCommands(TextWriter output, TextWriter error, TextReader input, ITerminal? terminal = null)
    {
        _terminal = terminal ?? new ConsoleTerminal();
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
        RootCommand root = MailboxCommandLine.Create(RunCommandAsync);

        // A response file would let an argument that starts with @, such as a message body, read a local file.
        ParseResult parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        if (parsed.Errors.Count > 0 && parsed.Action is not HelpAction)
        {
            return UsageError(parsed.Errors[0].Message);
        }

        var configuration = new InvocationConfiguration
        {
            Output = _out,
            Error = _error,
            EnableDefaultExceptionHandler = false,
            ProcessTerminationTimeout = null,
        };
        return await parsed.InvokeAsync(configuration, cancellationToken);
    }

    /// <summary>
    /// Connects to the daemon and runs <paramref name="handler"/> for the command in <paramref name="parsed"/>.
    /// </summary>
    private async Task<int> RunCommandAsync(ParseResult parsed, MailboxCommandLine.Handler handler, bool needsAgent, CancellationToken cancellationToken)
    {
        string? agent = parsed.GetValue(CliOptions.As) ?? Environment.GetEnvironmentVariable(ProtocolConstants.AgentEnvironmentVariable);
        if (needsAgent && string.IsNullOrEmpty(agent))
        {
            return UsageError($"The agent name is missing. Set {ProtocolConstants.AgentEnvironmentVariable} or pass --as.");
        }

        string socketPath = parsed.GetValue(CliOptions.Socket) ?? LocalSocket.ResolvePath();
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
            try
            {
                return await handler(this, client, parsed, agent ?? "", cancellationToken);
            }
            catch (DaemonConnectionLostException ex)
            {
                // The daemon stops or restarts, for example during an upgrade. The outcome of the request is unknown.
                _error.WriteLine($"mailbox: {ex.Message}");
                _error.WriteLine("The daemon may have stopped or restarted. Check that mailboxd is running, then run the command again.");
                return ExitUnreachable;
            }
        }
    }

    internal Task<int> InboxAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken) =>
        ExecuteAsync(client, new InboxRequest(agent, parsed.GetValue(CliOptions.All)), parsed, cancellationToken);

    internal Task<int> ReadAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken) =>
        ExecuteAsync(client, new ReadRequest(agent, parsed.GetRequiredValue(CliOptions.MessageId)), parsed, cancellationToken);

    internal Task<int> StatusAsync(LocalClient client, ParseResult parsed, CancellationToken cancellationToken) =>
        ExecuteAsync(client, new StatusRequest(), parsed, cancellationToken);

    internal async Task<int> ThreadAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken)
    {
        var request = new ThreadRequest(agent, parsed.GetValue(CliOptions.MessageId)!, parsed.GetValue(CliOptions.Limit));
        LocalResponse response = await client.SendAsync(request, cancellationToken);
        if (response is not ThreadResponse thread || parsed.GetValue(CliOptions.Json))
        {
            return Print(response, parsed);
        }

        _out.WriteLine($"Thread {thread.Thread}: {thread.Messages.Count} message{(thread.Messages.Count == 1 ? "" : "s")}");
        if (thread.Omitted > 0)
        {
            _out.WriteLine($"{thread.Omitted} older message{(thread.Omitted == 1 ? " is" : "s are")} omitted. Raise --limit to include more.");
        }

        foreach (ThreadEntry entry in thread.Messages)
        {
            _out.WriteLine();
            _out.WriteLine($"===== {(entry.Sent ? "sent" : "received")} =====");
            WriteMessage(_out, entry.Message);
        }

        return 0;
    }

    internal async Task<int> SendAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> to = Recipients(parsed.GetValue(CliOptions.To));
        string? subject = parsed.GetValue(CliOptions.Subject);
        if (to.Count == 0 || subject is null)
        {
            return UsageError("send requires --to and --subject.");
        }

        MessageKind? kind = ParseKind(parsed.GetValue(CliOptions.Kind) ?? "message");
        string? body = await ReadBodyAsync(parsed, cancellationToken);
        if (kind is null || body is null)
        {
            return ExitUsage;
        }

        var request = new SendRequest(agent, to, Recipients(parsed.GetValue(CliOptions.Cc)), kind.Value, subject, body);
        return await ExecuteAsync(client, request, parsed, cancellationToken);
    }

    internal async Task<int> ReplyAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken)
    {
        string messageId = parsed.GetRequiredValue(CliOptions.MessageId);
        bool senderOnly = parsed.GetValue(CliOptions.SenderOnly);
        if (senderOnly && parsed.GetValue(CliOptions.All))
        {
            return UsageError("Use either --all or --sender-only.");
        }

        LocalResponse original = await client.SendAsync(new ReadRequest(agent, messageId), cancellationToken);
        if (original is not ReadResponse { Message: MailMessage message })
        {
            return Print(original, parsed);
        }

        MessageKind? kind = ParseKind(parsed.GetValue(CliOptions.Kind) ?? (message.Kind == MessageKind.Task ? "result" : "message"));
        string? body = await ReadBodyAsync(parsed, cancellationToken);
        if (kind is null || body is null)
        {
            return ExitUsage;
        }

        // The reply goes to the sender, to the other recipients of the original message unless --sender-only is given, and to
        // the recipients given with --to and --cc, which adds agents to the thread, see docs/Design.md section 5.4. An address
        // appears once, as a primary recipient if given as one. The daemon removes the replying agent from the secondary
        // recipients.
        List<string> to = [message.From.ToString(), .. Recipients(parsed.GetValue(CliOptions.ReplyTo))];
        to = [.. to.Distinct(StringComparer.Ordinal)];
        IEnumerable<string> others = !senderOnly
            ? message.AllRecipients().Where(r => r != message.From).Select(r => r.ToString())
            : [];
        List<string> cc = [.. others.Concat(Recipients(parsed.GetValue(CliOptions.Cc))).Distinct(StringComparer.Ordinal).Except(to, StringComparer.Ordinal)];

        string subject = parsed.GetValue(CliOptions.Subject)
            ?? (message.Subject.StartsWith("Re: ", StringComparison.Ordinal) ? message.Subject : $"Re: {message.Subject}");
        if (subject.Length > ProtocolConstants.MaxSubjectLength)
        {
            subject = subject[..ProtocolConstants.MaxSubjectLength];
        }

        var request = new SendRequest(agent, to, cc, kind.Value, subject, body, message.Id);
        return await ExecuteAsync(client, request, parsed, cancellationToken);
    }

    internal Task<int> SentAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken) =>
        ExecuteAsync(client, new SentRequest(agent, parsed.GetValue(CliOptions.Limit)), parsed, cancellationToken);

    private async Task<int> ExecuteAsync(LocalClient client, LocalRequest request, ParseResult parsed, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(request, cancellationToken);
        return Print(response, parsed);
    }

    private int Print(LocalResponse response, ParseResult parsed) => Print(response, parsed.GetValue(CliOptions.Json));

    /// <summary>
    /// Prints <paramref name="response"/> as JSON or as text, and returns the exit code that corresponds to it.
    /// </summary>
    private int Print(LocalResponse response, bool json)
    {
        if (json)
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
                    _out.WriteLine($"{entry.MessageId} {(entry.Read ? ' ' : '*')} {MessageKindText.Format(entry.Kind),-8} {entry.From,-24} {Date(entry.CreatedAt)}  {entry.Subject}");
                }

                break;

            case ReadResponse read:
                WriteMessage(_out, read.Message);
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

    /// <summary>
    /// Writes the header lines and the body of <paramref name="message"/> to <paramref name="output"/>.
    /// </summary>
    internal static void WriteMessage(TextWriter output, MailMessage message)
    {
        output.WriteLine($"Id:       {message.Id}");
        output.WriteLine($"Thread:   {message.Thread}");
        if (message.InReplyTo is not null)
        {
            output.WriteLine($"Reply-To: {message.InReplyTo}");
        }

        output.WriteLine($"From:     {message.From}");
        output.WriteLine($"To:       {string.Join(", ", message.To)}");
        if (message.Cc.Count > 0)
        {
            output.WriteLine($"Cc:       {string.Join(", ", message.Cc)}");
        }

        output.WriteLine($"Kind:     {MessageKindText.Format(message.Kind)}");
        output.WriteLine($"Date:     {Date(message.CreatedAt)}");
        output.WriteLine($"Subject:  {message.Subject}");
        output.WriteLine();
        output.WriteLine(message.Body);
    }

    private async Task<string?> ReadBodyAsync(ParseResult parsed, CancellationToken cancellationToken)
    {
        string? body = parsed.GetValue(CliOptions.Body);
        string? bodyFile = parsed.GetValue(CliOptions.BodyFile);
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
        MessageKind? kind = MessageKindText.TryParse(text);
        if (kind is null)
        {
            UsageError($"Invalid --kind '{text}'. Use message, task, result or question.");
        }

        return kind;
    }

    /// <summary>
    /// Returns the recipients given by repeated options, each of which may list several recipients separated by commas.
    /// </summary>
    private static List<string> Recipients(string[]? values) =>
        (values ?? []).SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)).ToList();

    private int UsageError(string detail)
    {
        _error.WriteLine($"mailbox: {detail}");
        _error.WriteLine("Run 'mailbox --help' for usage.");
        return ExitUsage;
    }

    /// <summary>
    /// Formats <paramref name="time"/> in local time with the UTC offset, for example <c>2026-12-10 17:00 +09:00</c>.
    /// </summary>
    /// <remarks>
    /// The offset is shown because agents copy displayed times into messages for machines in other time zones.
    /// </remarks>
    /// <param name="time">The time.</param>
    /// <param name="zone">The time zone of the display. The default is the local time zone.</param>
    internal static string Date(DateTimeOffset time, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(time, zone ?? TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats <paramref name="time"/> like <see cref="Date"/>, with seconds.
    /// </summary>
    internal static string DateWithSeconds(DateTimeOffset time, TimeZoneInfo? zone = null) =>
        TimeZoneInfo.ConvertTime(time, zone ?? TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
}
