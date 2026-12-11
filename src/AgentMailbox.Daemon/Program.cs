using System.CommandLine;
using System.CommandLine.Help;
using System.Runtime.InteropServices;

using AgentMailbox.Daemon.Configuration;

namespace AgentMailbox.Daemon;

/// <summary>
/// The entry point of <c>mailboxd</c>.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var configOption = new Option<string>("--config")
        {
            Description = "Configuration file. Default: $XDG_CONFIG_HOME/agent-mailbox/mailboxd.toml",
            HelpName = "file",
        };
        var root = new RootCommand("The daemon of agent-mailbox. It connects this machine to the hub and serves the local socket of the mailbox command.")
        {
            configOption,
        };
        root.Directives.Clear();
        root.SetAction((parsed, _) => RunAsync(parsed.GetValue(configOption) ?? DaemonConfig.DefaultPath()));

        ParseResult parsed = root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });
        if (parsed.Errors.Count > 0 && parsed.Action is not HelpAction)
        {
            Console.Error.WriteLine($"mailboxd: {parsed.Errors[0].Message}");
            Console.Error.WriteLine("Run 'mailboxd --help' for usage.");
            return 2;
        }

        // The daemon registers its own handlers of SIGINT and SIGTERM.
        return await parsed.InvokeAsync(new InvocationConfiguration { EnableDefaultExceptionHandler = false, ProcessTerminationTimeout = null });
    }

    private static async Task<int> RunAsync(string configPath)
    {
        DaemonConfig config;
        try
        {
            config = DaemonConfig.Load(configPath, warning => Console.Error.WriteLine($"mailboxd: warning: {warning}"));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"mailboxd: {ex.Message}");
            return 1;
        }

        LogFile? logFile = null;
        if (config.LogFile is not null)
        {
            try
            {
                logFile = LogFile.Open(config.LogFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"mailboxd: warning: cannot open the log file {config.LogFile}: {ex.Message}");
            }
        }

        using var log = new DaemonLog(Console.Error, logFile);
        if (logFile is not null)
        {
            log.Info($"Logging to {config.LogFile}");
        }

        using var stop = new CancellationTokenSource();
        using PosixSignalRegistration sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);

        DaemonHost host;
        try
        {
            host = new DaemonHost(config, log);
        }
        catch (FileSystem.FileSystemException ex)
        {
            Console.Error.WriteLine($"mailboxd: {ex.Message}");
            return 1;
        }

        using (host)
        {
            try
            {
                await host.RunAsync(stop.Token);
            }
            catch (IOException ex)
            {
                Console.Error.WriteLine($"mailboxd: {ex.Message}");
                return 1;
            }
        }

        log.Info("Stopped");
        return 0;

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            stop.Cancel();
        }
    }
}
