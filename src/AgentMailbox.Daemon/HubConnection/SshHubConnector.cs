using System.ComponentModel;
using System.Diagnostics;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Serialization;
using AgentMailbox.Protocol.Transport;

namespace AgentMailbox.Daemon.HubConnection;

/// <summary>
/// Connects to the hub over SSH, see <c>docs/Design.md</c> section 10.
/// </summary>
/// <remarks>
/// The daemon runs the local ssh client with fixed options. The SSH key of the machine is restricted on the
/// hub host to <c>mailbox-hub relay</c> by a forced command, therefore the remote command is not chosen here.
/// The daemon sends a <see cref="StreamPreamble"/> and then exchanges frames as JSON lines over the standard
/// input and output of ssh.
/// </remarks>
internal sealed class SshHubConnector : HubConnector
{
    /// <summary>
    /// The most lines of the standard error of ssh that are copied to the daemon log per connection.
    /// </summary>
    public const int MaxLoggedErrorLines = 20;

    private readonly DaemonConfig _config;
    private readonly DaemonLog _log;

    public SshHubConnector(DaemonConfig config, DaemonLog log)
    {
        _config = config;
        _log = log;
    }

    /// <inheritdoc/>
    public override string Description => _config.HubUri.ToString();

    /// <summary>
    /// Returns the arguments of ssh for <paramref name="config"/>.
    /// </summary>
    public static IReadOnlyList<string> Arguments(DaemonConfig config)
    {
        var arguments = new List<string>
        {
            "-T",
            "-F", "none",
            "-o", "BatchMode=yes",
            "-o", "IdentitiesOnly=yes",
            "-o", "StrictHostKeyChecking=yes",
            "-o", "ClearAllForwardings=yes",
            "-o", "ServerAliveInterval=30",
            "-o", "ServerAliveCountMax=3",
            "-o", "ConnectTimeout=15",
            "-i", config.SshIdentity!,
        };
        if (config.SshKnownHosts is not null)
        {
            // Values of -o follow the syntax of ssh_config, in which quotes keep a path with spaces together.
            arguments.Add("-o");
            arguments.Add($"UserKnownHostsFile=\"{config.SshKnownHosts}\"");
        }

        if (config.HubUri.Port > 0)
        {
            arguments.Add("-p");
            arguments.Add(config.HubUri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        arguments.Add("--");
        arguments.Add($"{Uri.UnescapeDataString(config.HubUri.UserInfo)}@{config.HubUri.Host}");
        return arguments;
    }

    /// <inheritdoc/>
    public override async Task<FrameChannel> ConnectAsync(CancellationToken cancellationToken)
    {
        // A missing key file makes ssh fall back to the default keys of the user.
        if (!File.Exists(_config.SshIdentity))
        {
            throw new InvalidDataException($"ssh_identity '{_config.SshIdentity}' does not exist.");
        }

        var start = new ProcessStartInfo(_config.SshCommand)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in Arguments(_config))
        {
            start.ArgumentList.Add(argument);
        }

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new IOException($"Could not start {_config.SshCommand}.");
        }
        catch (Win32Exception ex)
        {
            throw new IOException($"Could not start {_config.SshCommand}: {ex.Message}", ex);
        }

        _ = LogErrorsAsync(process.StandardError);
        var owner = new ProcessOwner(process);
        try
        {
            Stream input = process.StandardOutput.BaseStream;
            Stream output = process.StandardInput.BaseStream;
            var lines = new JsonLineChannel(input, output);
            await lines.WriteAsync(new StreamPreamble(ProtocolConstants.ProtocolVersion), ProtocolJsonContext.Default.StreamPreamble, cancellationToken);
            return new StreamFrameChannel(input, output, lines, owner);
        }
        catch
        {
            await owner.DisposeAsync();
            throw;
        }
    }

    private async Task LogErrorsAsync(StreamReader error)
    {
        try
        {
            int count = 0;
            while (await error.ReadLineAsync() is { } line)
            {
                if (count++ < MaxLoggedErrorLines && line.Length > 0)
                {
                    _log.Warn($"ssh: {line}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
        }
    }

    /// <summary>
    /// Ends the ssh process when the channel is disposed.
    /// </summary>
    private sealed class ProcessOwner : IAsyncDisposable
    {
        private readonly Process _process;

        public ProcessOwner(Process process)
        {
            _process = process;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }

                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _process.WaitForExitAsync(timeout.Token);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or OperationCanceledException)
            {
            }
            finally
            {
                _process.Dispose();
            }
        }
    }
}
