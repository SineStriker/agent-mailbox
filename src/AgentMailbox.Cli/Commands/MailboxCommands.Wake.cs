using System.CommandLine;
using System.CommandLine.Parsing;

using AgentMailbox.Protocol.Local;

namespace AgentMailbox.Cli.Commands;

internal sealed partial class MailboxCommands
{
    internal async Task<int> WakeSetAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken)
    {
        // Without '--', an option of mailbox such as --as would silently remain outside the registered command.
        if (!parsed.Tokens.Any(t => t.Type == TokenType.DoubleDash))
        {
            return UsageError("Separate the wake command with '--', as in: mailbox wake set -- <program> [<arg>...]");
        }

        string[] arguments = parsed.GetValue(CliOptions.WakeArguments) ?? [];
        var request = new WakeSetRequest(agent, arguments, Directory.GetCurrentDirectory());
        return PrintWake(await client.SendAsync(request, cancellationToken), parsed, "registered");
    }

    internal async Task<int> WakeShowAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken) =>
        PrintWake(await client.SendAsync(new WakeShowRequest(agent), cancellationToken), parsed, null);

    internal async Task<int> WakeClearAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken) =>
        PrintWake(await client.SendAsync(new WakeClearRequest(agent), cancellationToken), parsed, "removed");

    internal async Task<int> WaitAsync(LocalClient client, ParseResult parsed, string agent, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(new WaitRequest(agent), cancellationToken);
        if (response is not WaitResponse wait || parsed.GetValue(CliOptions.Json))
        {
            return Print(response, parsed);
        }

        _out.WriteLine($"{wait.Unread} unread message{(wait.Unread == 1 ? "" : "s")}");
        return 0;
    }

    /// <summary>
    /// Prints the answer of a wake request.
    /// </summary>
    /// <param name="response">The answer of the daemon.</param>
    /// <param name="parsed">The parsed command line.</param>
    /// <param name="action">The verb that describes a changed registration, or <see langword="null"/> for a show request.</param>
    private int PrintWake(LocalResponse response, ParseResult parsed, string? action)
    {
        if (response is not WakeResponse wake || parsed.GetValue(CliOptions.Json))
        {
            return Print(response, parsed);
        }

        if (wake.Command is not { } command)
        {
            _out.WriteLine($"No wake command is registered for {wake.Agent}.");
            return 0;
        }

        if (action is not null)
        {
            _out.WriteLine($"Wake command {action} for {wake.Agent}:");
        }

        _out.WriteLine($"command:    {string.Join(' ', command.Arguments.Select(Quote))}");
        _out.WriteLine($"directory:  {command.WorkingDirectory}");
        _out.WriteLine($"registered: {command.RegisteredAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        return 0;
    }

    /// <summary>
    /// Quotes <paramref name="argument"/> for display in the syntax of a POSIX shell, if it requires quotes.
    /// </summary>
    internal static string Quote(string argument) =>
        argument.Length > 0 && argument.All(c => char.IsAsciiLetterOrDigit(c) || "-_./:=@%+,".Contains(c, StringComparison.Ordinal))
            ? argument
            : "'" + argument.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
