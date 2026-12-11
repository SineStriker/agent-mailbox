using Tomlyn.Serialization;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The TOML representation of the daemon configuration file, see <c>docs/Design.md</c> section 11.2.
/// </summary>
/// <remarks>
/// The type mirrors the file layout. <see cref="DaemonConfig"/> holds the validated values.
/// </remarks>
internal sealed class DaemonConfigFile
{
    /// <summary>
    /// The machine identifier registered on the hub.
    /// </summary>
    [TomlPropertyName("machine_id")]
    public string? MachineId { get; set; }

    /// <summary>
    /// The base URL of the hub, with scheme <c>ws</c>, <c>wss</c>, <c>http</c> or <c>https</c>.
    /// </summary>
    [TomlPropertyName("hub_url")]
    public string? HubUrl { get; set; }

    /// <summary>
    /// The file that contains the machine token.
    /// </summary>
    [TomlPropertyName("token_file")]
    public string? TokenFile { get; set; }

    /// <summary>
    /// The path of the local socket. Optional.
    /// </summary>
    [TomlPropertyName("socket_path")]
    public string? SocketPath { get; set; }

    /// <summary>
    /// The directory of the daemon database. Optional.
    /// </summary>
    [TomlPropertyName("data_dir")]
    public string? DataDir { get; set; }

    /// <summary>
    /// The path of the daemon log. Optional.
    /// </summary>
    [TomlPropertyName("log_file")]
    public string? LogFile { get; set; }

    [TomlPropertyName("desktop_notifications")]
    public bool? DesktopNotifications { get; set; }

    [TomlPropertyName("wake_failure_notifications")]
    public bool? WakeFailureNotifications { get; set; }

    /// <summary>
    /// The method of desktop notifications on Windows: <c>powershell</c> or <c>notify_icon</c>. Optional; default <c>powershell</c>.
    /// </summary>
    [TomlPropertyName("windows_notifier")]
    public string? WindowsNotifier { get; set; }

    /// <summary>
    /// The interval between retries of a failed wake command, in seconds. Optional; no retry if absent.
    /// </summary>
    [TomlPropertyName("wake_retry_seconds")]
    public long? WakeRetrySeconds { get; set; }

    [TomlPropertyName("ssh_identity")]
    public string? SshIdentity { get; set; }

    [TomlPropertyName("ssh_known_hosts")]
    public string? SshKnownHosts { get; set; }

    [TomlPropertyName("ssh_command")]
    public string? SshCommand { get; set; }

    [TomlPropertyName("hub_certificate")]
    public string? HubCertificate { get; set; }

    /// <summary>
    /// The named roots that file operations may access. Optional.
    /// </summary>
    [TomlPropertyName("root")]
    public List<RootConfigFile>? Roots { get; set; }

    /// <summary>
    /// The limits of file operations. Optional.
    /// </summary>
    [TomlPropertyName("limits")]
    public LimitsConfigFile? Limits { get; set; }
}
