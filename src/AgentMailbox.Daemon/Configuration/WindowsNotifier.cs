namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The method of desktop notifications on Windows, see <c>docs/Design.md</c> section 7.3.
/// </summary>
internal enum WindowsNotifier
{
    /// <summary>
    /// A toast shown by Windows PowerShell under its own application identifier. Also used in WSL.
    /// </summary>
    PowerShell,

    /// <summary>
    /// A notification area icon of the daemon, through <c>Shell_NotifyIcon</c>.
    /// </summary>
    NotifyIcon,
}
