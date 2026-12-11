using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace AgentMailbox.Daemon.Notification;

/// <summary>
/// Shows a desktop notification when review items are pending for the machine, see <c>docs/Design.md</c> section 7.3,
/// or when the wake command of an agent fails, see section 9.2.
/// </summary>
/// <remarks>
/// A notification contains only a count, the machine identifier and, for a wake failure, the agent name, never the
/// content of a review item or a message. The program and its arguments are fixed by the daemon. Linux uses <c>notify-send</c>, WSL and
/// Windows use a Windows toast through Windows PowerShell, and macOS uses <c>osascript</c>. On Windows, a <see cref="NotifyIcon"/>
/// replaces Windows PowerShell if the configuration selects it.
/// </remarks>
internal sealed class DesktopNotifier
{
    /// <summary>
    /// The title of every notification.
    /// </summary>
    public const string Title = "agent-mailbox";

    /// <summary>
    /// The application identifier under which Windows shows the toast: the identifier of Windows PowerShell.
    /// </summary>
    private const string ToastAppId = @"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe";

    private const string WslPowerShell = "/mnt/c/Windows/System32/WindowsPowerShell/v1.0/powershell.exe";

    private readonly string _machineId;
    private readonly DaemonLog _log;
    private readonly NotifyIcon? _icon;
    private int _running;

    /// <summary>
    /// The notification area icon, or <see langword="null"/>. The owner of the notifier disposes the icon.
    /// </summary>
    public IDisposable? Icon => _icon;

    /// <param name="machineId">The identifier of this machine.</param>
    /// <param name="log">The daemon log.</param>
    /// <param name="icon">The notification area icon that shows the notifications on Windows, or <see langword="null"/> to start a program per notification.</param>
    public DesktopNotifier(string machineId, DaemonLog log, NotifyIcon? icon = null)
    {
        _machineId = machineId;
        _log = log;
        _icon = icon;
    }

    /// <summary>
    /// Returns the text of the notification for <paramref name="pending"/> items on <paramref name="machineId"/>.
    /// </summary>
    public static string Text(string machineId, int pending) =>
        $"{pending} review item{(pending == 1 ? "" : "s")} pending on {machineId}. Review them with mailbox review.";

    /// <summary>
    /// Returns the text of the notification that the wake command of <paramref name="agent"/> failed with <paramref name="unread"/> unread messages.
    /// </summary>
    public static string WakeFailureText(string machineId, string agent, int unread) =>
        $"{unread} unread message{(unread == 1 ? "" : "s")} for {agent} on {machineId}. The wake command failed. Read them with mailbox inbox --as {agent}.";

    /// <summary>
    /// Returns the program and arguments that show <paramref name="text"/> on the current platform, or <see langword="null"/> if the platform has no supported method.
    /// </summary>
    /// <param name="text">The text, which must not contain quotes or markup characters.</param>
    /// <param name="wsl">Whether the daemon runs in WSL.</param>
    /// <param name="findProgram">Returns the path of a program found in <c>PATH</c>, or <see langword="null"/>.</param>
    public static (string Program, IReadOnlyList<string> Arguments)? Command(string text, bool wsl, Func<string, string?> findProgram)
    {
        if (text.IndexOfAny(['\'', '"', '<', '>', '&', '\\']) >= 0 || text.Any(char.IsControl))
        {
            throw new ArgumentException("The notification text contains a quote, markup or a control character.", nameof(text));
        }

        if (OperatingSystem.IsWindows() || wsl)
        {
            string? powershell = findProgram("powershell.exe") ?? (wsl && File.Exists(WslPowerShell) ? WslPowerShell : null);
            return powershell is null ? null : (powershell, ["-NoProfile", "-NonInteractive", "-EncodedCommand", EncodeToastScript(text)]);
        }

        if (OperatingSystem.IsMacOS())
        {
            return ("osascript", ["-e", $"display notification \"{text}\" with title \"{Title}\""]);
        }

        string? notifySend = findProgram("notify-send");
        return notifySend is null ? null : (notifySend, ["--app-name", Title, Title, text]);
    }

    /// <summary>
    /// Shows a notification for <paramref name="pending"/> items, unless a notification is still being shown.
    /// </summary>
    public void Show(int pending)
    {
        if (pending > 0)
        {
            ShowText(Text(_machineId, pending));
        }
    }

    /// <summary>
    /// Shows a notification that the wake command of <paramref name="agent"/> failed, unless a notification is still being shown.
    /// </summary>
    public void ShowWakeFailure(string agent, int unread)
    {
        if (unread > 0)
        {
            _log.Info($"Requested a desktop notification for the failed wake of {agent} with {unread} unread message(s).");
            ShowText(WakeFailureText(_machineId, agent, unread));
        }
    }

    private void ShowText(string text)
    {
        if (_icon is not null && OperatingSystem.IsWindows())
        {
            try
            {
                _icon.Show(Title, text);
                _log.Info("Showed a desktop notification through the notification area icon.");
            }
            catch (Win32Exception ex)
            {
                _log.Warn($"Could not show a desktop notification: {ex.Message}");
            }

            return;
        }

        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            _log.Info("Skipped a desktop notification because another notification is running.");
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await RunAsync(text);
            }
            catch (Exception ex)
            {
                _log.Warn($"Could not show a desktop notification: {ex.Message}");
            }
            finally
            {
                Volatile.Write(ref _running, 0);
            }
        });
    }

    private async Task RunAsync(string text)
    {
        (string Program, IReadOnlyList<string> Arguments)? command = Command(text, IsWsl(), FindInPath);
        if (command is null)
        {
            _log.Warn("Desktop notifications are enabled, but no notification program is available. Install notify-send (libnotify).");
            return;
        }

        var start = new ProcessStartInfo(command.Value.Program)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string argument in command.Value.Arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            _log.Info($"Starting the desktop notification program: {command.Value.Program}");
            using Process process = Process.Start(start) ?? throw new IOException($"Could not start {command.Value.Program}.");
            process.StandardInput.Close();
            Task<string> error = process.StandardError.ReadToEndAsync();
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                _log.Warn($"The desktop notification did not finish within 30 seconds: {command.Value.Program}");
                return;
            }

            string standardError = (await error).Trim();
            await output;
            if (process.ExitCode != 0)
            {
                _log.Warn($"The desktop notification failed with exit code {process.ExitCode}: {standardError}");
            }
            else if (standardError.Length > 0)
            {
                _log.Info($"The desktop notification program exited with code 0 and reported: {standardError}");
            }
            else
            {
                _log.Info("The desktop notification program exited with code 0.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            _log.Warn($"Could not show a desktop notification: {ex.Message}");
        }
    }

    /// <summary>
    /// Returns the PowerShell script that shows <paramref name="text"/> as a toast, encoded for <c>-EncodedCommand</c>.
    /// </summary>
    private static string EncodeToastScript(string text)
    {
        string script = string.Join('\n',
            "$ErrorActionPreference = 'Stop'",
            "$ProgressPreference = 'SilentlyContinue'",
            "[Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null",
            "[Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null",
            "$xml = New-Object Windows.Data.Xml.Dom.XmlDocument",
            $"$xml.LoadXml('<toast><visual><binding template=\"ToastGeneric\"><text>{Title}</text><text>{text}</text></binding></visual></toast>')",
            "$toast = New-Object Windows.UI.Notifications.ToastNotification $xml",
            $"[Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('{ToastAppId}').Show($toast)");
        return Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
    }

    /// <summary>
    /// Returns whether the process runs in WSL.
    /// </summary>
    private static bool IsWsl() =>
        OperatingSystem.IsLinux() && (Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") is { Length: > 0 } || File.Exists("/proc/sys/fs/binfmt_misc/WSLInterop"));

    private static string? FindInPath(string program)
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(directory, program);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
