using System.Runtime.InteropServices;

using AgentMailbox.Daemon.Configuration;

namespace AgentMailbox.Daemon;

/// <summary>
/// The entry point of <c>mailboxd</c>.
/// </summary>
internal static class Program
{
    private const string Usage = """
        Usage:
          mailboxd [--config <file>]

        Options:
          --config <file>   Configuration file. Default: $XDG_CONFIG_HOME/agent-mailbox/mailboxd.toml
        """;

    private static async Task<int> Main(string[] args)
    {
        string configPath = DaemonConfig.DefaultPath();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--config" when i + 1 < args.Length:
                    configPath = args[++i];
                    break;
                case "-h" or "--help":
                    Console.WriteLine(Usage);
                    return 0;
                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }

        DaemonConfig config;
        try
        {
            config = DaemonConfig.Load(configPath);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"mailboxd: {ex.Message}");
            return 1;
        }

        var log = new DaemonLog(Console.Error);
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
