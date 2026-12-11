using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using AgentMailbox.Daemon.Storage;
using AgentMailbox.Protocol.Local;

namespace AgentMailbox.Daemon.Wake;

/// <summary>
/// Runs the registered wake commands of agents and answers waits for new messages, see <c>docs/Design.md</c> section 9.
/// </summary>
/// <remarks>
/// A wake command receives the agent name and the number of unread messages in environment variables and
/// nothing else, therefore the sender of a message determines when a command runs but not what it runs.
/// </remarks>
internal sealed class WakeService : IDisposable
{
    /// <summary>
    /// The size of a wake log above which the log is rotated before the next run.
    /// </summary>
    public const long MaxLogSize = 1024 * 1024;

    private readonly DaemonStore _store;
    private readonly string _logDirectory;
    private readonly TimeSpan _delay;
    private readonly DaemonLog _log;
    private readonly Action<string, int>? _failed;
    private readonly TimeSpan? _retry;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _lock = new();
    private readonly Dictionary<string, AgentState> _agents = new(StringComparer.Ordinal);

    /// <param name="store">The store that holds the registrations and the inboxes.</param>
    /// <param name="logDirectory">The directory of the wake logs.</param>
    /// <param name="delay">The merge window between the first new message and the run.</param>
    /// <param name="log">The daemon log.</param>
    /// <param name="failed">
    /// Receives the agent and its number of unread messages when a wake command cannot start or exits with a non-zero
    /// code, once per sequence of failures: after a failure it is called again only after a run of the agent succeeds.
    /// </param>
    /// <param name="retry">
    /// The interval after which a failed command runs again while the agent has unread messages, or <see langword="null"/> for no retry.
    /// A new message during the interval runs the command after the merge window instead.
    /// </param>
    public WakeService(DaemonStore store, string logDirectory, TimeSpan delay, DaemonLog log, Action<string, int>? failed = null, TimeSpan? retry = null)
    {
        _retry = retry;
        _store = store;
        _logDirectory = logDirectory;
        _delay = delay;
        _log = log;
        _failed = failed;
    }

    /// <summary>
    /// Records that the inboxes of <paramref name="agents"/> received a message.
    /// </summary>
    public void OnMessageReceived(IReadOnlyList<string> agents)
    {
        foreach (string agent in agents)
        {
            lock (_lock)
            {
                AgentState state = State(agent);
                state.Arrived.TrySetResult();
                state.Arrived = NewSignal();
                if (state.Running)
                {
                    state.Pending = true;
                }
                else if (!state.Scheduled)
                {
                    state.Scheduled = true;
                    _ = RunAfterDelayAsync(agent);
                }
            }
        }
    }

    /// <summary>
    /// Completes when <paramref name="agent"/> has unread messages.
    /// </summary>
    /// <returns>The number of unread messages.</returns>
    public async Task<int> WaitAsync(string agent, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        while (true)
        {
            // The signal is taken before the count, therefore a message stored between both steps completes the signal.
            Task arrived;
            lock (_lock)
            {
                arrived = State(agent).Arrived.Task;
            }

            int unread = _store.UnreadCount(agent);
            if (unread > 0)
            {
                return unread;
            }

            await arrived.WaitAsync(linked.Token);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }

    private async Task RunAfterDelayAsync(string agent)
    {
        try
        {
            await Task.Delay(_delay, _stop.Token);
            while (true)
            {
                lock (_lock)
                {
                    AgentState state = State(agent);
                    state.Scheduled = false;
                    state.Running = true;
                    state.Pending = false;
                }

                bool again = false;
                bool? succeeded = null;
                try
                {
                    succeeded = await RunOnceAsync(agent, _stop.Token);
                    Report(agent, succeeded);
                }
                finally
                {
                    // The end of the run and the decision to run again share one lock, therefore a message
                    // that arrives in between either sets Pending or schedules a new run, but not both.
                    lock (_lock)
                    {
                        AgentState state = State(agent);
                        state.Running = false;
                        if (state.Pending)
                        {
                            state.Pending = false;
                            state.Scheduled = true;
                            again = true;
                        }
                    }
                }

                if (!again && (succeeded != false || _retry is not { } retry || !await WaitForRetryAsync(agent, retry)))
                {
                    break;
                }

                await Task.Delay(_delay, _stop.Token);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
        }
        catch (Exception ex)
        {
            _log.Warn($"Wake of {agent} failed: {ex.Message}");
            lock (_lock)
            {
                AgentState state = State(agent);
                state.Scheduled = false;
                state.Running = false;
            }

            Report(agent, false);
        }
    }

    /// <summary>
    /// Waits <paramref name="retry"/> after a failed run, or until a new message arrives.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if this task runs the command again: after the interval, or after the merge window that a new message starts.
    /// <see langword="false"/> if a message already scheduled another run.
    /// </returns>
    private async Task<bool> WaitForRetryAsync(string agent, TimeSpan retry)
    {
        Task arrived;
        lock (_lock)
        {
            AgentState state = State(agent);
            if (state.Scheduled || state.Running)
            {
                return false;
            }

            // Scheduled keeps OnMessageReceived from starting a second task; a message completes Arrived instead.
            state.Scheduled = true;
            arrived = state.Arrived.Task;
        }

        using var interval = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        Task elapsed = Task.Delay(retry, interval.Token);
        Task first = await Task.WhenAny(elapsed, arrived);
        await interval.CancelAsync();
        _stop.Token.ThrowIfCancellationRequested();
        if (first == elapsed)
        {
            _log.Info($"Retrying the wake command of {agent} after {retry.TotalSeconds:0} s");
        }

        return true;
    }

    /// <summary>
    /// Records the outcome of a run and calls the failure callback for the first failure after a success.
    /// </summary>
    /// <param name="agent">The agent.</param>
    /// <param name="succeeded">Whether the command exited with code 0, or <see langword="null"/> if no command ran.</param>
    private void Report(string agent, bool? succeeded)
    {
        if (succeeded is null)
        {
            return;
        }

        bool notify;
        lock (_lock)
        {
            AgentState state = State(agent);
            notify = succeeded == false && !state.FailureReported;
            state.FailureReported = succeeded == false;
        }

        if (notify && _failed is not null)
        {
            try
            {
                _failed(agent, _store.UnreadCount(agent));
            }
            catch (Exception ex)
            {
                _log.Warn($"Could not report the failed wake of {agent}: {ex.Message}");
            }
        }
    }

    /// <returns>Whether the command exited with code 0, or <see langword="null"/> if no command ran.</returns>
    private async Task<bool?> RunOnceAsync(string agent, CancellationToken cancellationToken)
    {
        WakeCommand? command = _store.GetWake(agent);
        if (command is null)
        {
            return null;
        }

        // Messages that the agent has read during the merge window require no wake.
        int unread = _store.UnreadCount(agent);
        if (unread == 0)
        {
            return null;
        }

        var start = new ProcessStartInfo(command.Arguments[0])
        {
            WorkingDirectory = command.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in command.Arguments.Skip(1))
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["MAILBOX_AGENT"] = agent;
        start.Environment["MAILBOX_UNREAD"] = unread.ToString(CultureInfo.InvariantCulture);

        using StreamWriter writer = OpenLog(agent);
        var gate = new Lock();
        void Write(string line)
        {
            lock (gate)
            {
                writer.WriteLine(line);
            }
        }

        Write($"[{DateTimeOffset.UtcNow:O}] wake with {unread} unread message(s)");
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) { Write(e.Data); } };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) { Write(e.Data); } };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Write($"[{DateTimeOffset.UtcNow:O}] could not start {command.Arguments[0]}: {ex.Message}");
            _log.Warn($"Could not start the wake command of {agent}: {ex.Message}");
            return false;
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _log.Info($"Started the wake command of {agent}");
        await process.WaitForExitAsync(cancellationToken);
        Write($"[{DateTimeOffset.UtcNow:O}] exit code {process.ExitCode}");
        if (process.ExitCode != 0)
        {
            _log.Warn($"The wake command of {agent} exited with code {process.ExitCode}");
            return false;
        }

        return true;
    }

    private StreamWriter OpenLog(string agent)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_logDirectory);
        }
        else
        {
            Directory.CreateDirectory(_logDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        string path = Path.Combine(_logDirectory, agent + ".log");
        var info = new FileInfo(path);
        if (info.Exists && info.Length > MaxLogSize)
        {
            File.Move(path, path + ".1", overwrite: true);
        }

        var options = new FileStreamOptions { Mode = FileMode.Append, Access = FileAccess.Write, Share = FileShare.Read };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new StreamWriter(new FileStream(path, options)) { AutoFlush = true };
    }

    private AgentState State(string agent)
    {
        if (!_agents.TryGetValue(agent, out AgentState? state))
        {
            state = new AgentState();
            _agents[agent] = state;
        }

        return state;
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class AgentState
    {
        public TaskCompletionSource Arrived { get; set; } = NewSignal();

        public bool Scheduled { get; set; }

        public bool Running { get; set; }

        public bool Pending { get; set; }

        /// <summary>
        /// Whether the last run failed and the failure was reported.
        /// </summary>
        public bool FailureReported { get; set; }
    }
}
