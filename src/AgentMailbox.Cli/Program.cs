using AgentMailbox.Cli.Commands;

namespace AgentMailbox.Cli;

/// <summary>
/// The entry point of <c>mailbox</c>.
/// </summary>
internal static class Program
{
    private static Task<int> Main(string[] args) =>
        new MailboxCommands(Console.Out, Console.Error, Console.In).RunAsync(args, CancellationToken.None);
}
