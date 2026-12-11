using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Text;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Local;

using Tomlyn;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The validated daemon configuration.
/// </summary>
/// <param name="MachineId">The machine identifier registered on the hub.</param>
/// <param name="HubUri">The WebSocket URI of the hub endpoint, or the <c>ssh://user@host[:port]</c> URI of the SSH transport.</param>
/// <param name="TokenFile">The absolute path of the token file. Empty for the SSH transport, which authenticates with the SSH key.</param>
/// <param name="SocketPath">The absolute path of the local socket.</param>
/// <param name="DataDirectory">The absolute path of the data directory.</param>
/// <param name="Roots">The named roots that file operations may access. Default: none, which rejects every file operation.</param>
/// <param name="FileLimits">The limits of file operations. Default: <see cref="FileLimits.Default"/>.</param>
/// <param name="MaxRequestsPerMinute">The largest number of file requests that one machine may make per minute.</param>
/// <param name="SshIdentity">The absolute path of the private SSH key of the SSH transport.</param>
/// <param name="SshKnownHosts">The absolute path of the known_hosts file of the SSH transport, or <see langword="null"/> for the default of ssh.</param>
/// <param name="SshCommand">The ssh executable of the SSH transport.</param>
/// <param name="DesktopNotifications">Whether the daemon shows a desktop notification when review items of the machine are pending. Default: off.</param>
/// <param name="WakeFailureNotifications">Whether the daemon shows a desktop notification when the wake command of an agent fails. Default: off.</param>
/// <param name="HubCertificates">The certificates that the hub certificate must chain to, instead of the trust store of the system, or <see langword="null"/> to use the system.</param>
/// <param name="WakeDelay">The merge window of wake commands. Default: <see cref="DefaultWakeDelay"/>.</param>
/// <param name="WakeRetryInterval">The interval between retries of a failed wake command, or <see langword="null"/> for no retry, see <c>docs/Design.md</c> section 9.2.</param>
/// <param name="LogFile">The absolute path of the daemon log, or <see langword="null"/> to write the log to standard error only.</param>
/// <param name="WindowsNotifier">The method of desktop notifications on Windows, see <c>docs/Design.md</c> section 7.3.</param>
internal sealed record DaemonConfig(
    string MachineId,
    Uri HubUri,
    string TokenFile,
    string SocketPath,
    string DataDirectory,
    IReadOnlyList<RootOptions>? Roots = null,
    FileLimits? FileLimits = null,
    int MaxRequestsPerMinute = DaemonConfig.DefaultMaxRequestsPerMinute,
    TimeSpan? WakeDelay = null,
    X509Certificate2Collection? HubCertificates = null,
    string? SshIdentity = null,
    string? SshKnownHosts = null,
    string SshCommand = "ssh",
    bool DesktopNotifications = false,
    bool WakeFailureNotifications = false,
    string? LogFile = null,
    TimeSpan? WakeRetryInterval = null,
    WindowsNotifier WindowsNotifier = WindowsNotifier.PowerShell)
{
    /// <summary>
    /// Returns whether the daemon connects over the SSH transport.
    /// </summary>
    public bool UsesSsh => HubUri.Scheme == "ssh";

    /// <summary>
    /// The default of <see cref="WakeDelay"/>, see <c>docs/Design.md</c> section 9.2.
    /// </summary>
    public static readonly TimeSpan DefaultWakeDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// The default of <see cref="MaxRequestsPerMinute"/>.
    /// </summary>
    public const int DefaultMaxRequestsPerMinute = 600;

    /// <summary>
    /// The configured roots, or an empty list.
    /// </summary>
    public IReadOnlyList<RootOptions> RootOptions => Roots ?? [];

    /// <summary>
    /// The configured limits, or the defaults.
    /// </summary>
    public FileLimits Limits => FileLimits ?? FileLimits.Default;

    /// <summary>
    /// Returns the path of the audit log inside <see cref="DataDirectory"/>.
    /// </summary>
    public string AuditLogPath => Path.Combine(DataDirectory, "audit.log");

    /// <summary>
    /// Returns the merge window of wake commands.
    /// </summary>
    public TimeSpan WakeDelayOrDefault => WakeDelay ?? DefaultWakeDelay;

    /// <summary>
    /// The smallest value of <c>wake_retry_seconds</c>.
    /// </summary>
    public const int MinWakeRetrySeconds = 10;

    /// <summary>
    /// The largest value of <c>wake_retry_seconds</c>, one day.
    /// </summary>
    public const int MaxWakeRetrySeconds = 86_400;

    /// <summary>
    /// Returns the directory of the wake logs inside <see cref="DataDirectory"/>.
    /// </summary>
    public string WakeLogDirectory => Path.Combine(DataDirectory, "wake");

    /// <summary>
    /// Returns the default configuration path, <c>$XDG_CONFIG_HOME/agent-mailbox/mailboxd.toml</c> or <c>~/.config/agent-mailbox/mailboxd.toml</c>.
    /// </summary>
    public static string DefaultPath()
    {
        string? configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string baseDir = string.IsNullOrEmpty(configHome) ? Path.Combine(Home(), ".config") : configHome;
        return Path.Combine(baseDir, "agent-mailbox", "mailboxd.toml");
    }

    /// <summary>
    /// Returns the database path inside <see cref="DataDirectory"/>.
    /// </summary>
    public string DatabasePath => Path.Combine(DataDirectory, "daemon.db");

    /// <summary>
    /// Reads and validates the configuration file at <paramref name="path"/>.
    /// </summary>
    /// <remarks>
    /// Relative paths in the file are resolved against the directory of the file. A leading <c>~/</c> is
    /// resolved against the home directory.
    /// </remarks>
    /// <param name="path">The configuration file.</param>
    /// <param name="warn">Receives a warning for each key that no setting uses.</param>
    /// <exception cref="InvalidDataException">Thrown if the file is malformed or a required value is missing or invalid.</exception>
    public static DaemonConfig Load(string path, Action<string>? warn = null)
    {
        string text = File.ReadAllText(path);
        DaemonConfigFile file;
        try
        {
            file = TomlSerializer.Deserialize(text, DaemonTomlContext.Default.DaemonConfigFile)
                ?? throw new InvalidDataException("The configuration file is empty.");
            foreach (string key in UnknownKeys.Find(text))
            {
                warn?.Invoke($"{path}: unknown key '{key}' is ignored.");
            }
        }
        catch (TomlException ex)
        {
            throw new InvalidDataException($"{path}: {ex.Message}", ex);
        }

        string baseDir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        return FromFile(file, baseDir);
    }

    /// <summary>
    /// Validates <paramref name="file"/>, resolving relative paths against <paramref name="baseDir"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">Thrown if a required value is missing or invalid.</exception>
    public static DaemonConfig FromFile(DaemonConfigFile file, string baseDir)
    {
        string machineId = file.MachineId ?? throw new InvalidDataException("machine_id is required.");
        if (!Identifier.IsValid(machineId))
        {
            throw new InvalidDataException($"machine_id '{machineId}' is invalid. Use 1 to 32 characters from a-z, 0-9 and '-'.");
        }

        string hubUrl = file.HubUrl ?? throw new InvalidDataException("hub_url is required.");
        if (hubUrl.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
        {
            return FromSshFile(file, machineId, hubUrl, baseDir);
        }

        string tokenFile = file.TokenFile ?? throw new InvalidDataException("token_file is required.");
        (FileLimits limits, int maxRequests) = ReadLimits(file.Limits);
        Uri hubUri = ToWebSocketUri(hubUrl);

        // The connection carries the machine token and the passwords of review actions.
        if (hubUri.Scheme == "ws" && !hubUri.IsLoopback)
        {
            throw new InvalidDataException($"hub_url '{hubUrl}' connects without TLS to a host other than loopback. Use an https or wss URL.");
        }

        return new DaemonConfig(
            machineId,
            hubUri,
            ResolvePath(tokenFile, baseDir),
            file.SocketPath is null ? LocalSocket.DefaultPath() : ResolvePath(file.SocketPath, baseDir),
            file.DataDir is null ? DefaultDataDirectory() : ResolvePath(file.DataDir, baseDir),
            ReadRoots(file.Roots ?? [], baseDir),
            limits,
            maxRequests,
            HubCertificates: file.HubCertificate is null ? null : ReadCertificates(ResolvePath(file.HubCertificate, baseDir)),
            DesktopNotifications: file.DesktopNotifications ?? false,
            WakeFailureNotifications: file.WakeFailureNotifications ?? false,
            LogFile: file.LogFile is null ? DefaultLogFile() : ResolvePath(file.LogFile, baseDir),
            WakeRetryInterval: ReadWakeRetry(file.WakeRetrySeconds),
            WindowsNotifier: ReadWindowsNotifier(file.WindowsNotifier));
    }

    /// <summary>
    /// Reads the configuration of the SSH transport, see <c>docs/Design.md</c> section 10.
    /// </summary>
    private static DaemonConfig FromSshFile(DaemonConfigFile file, string machineId, string hubUrl, string baseDir)
    {
        if (!Uri.TryCreate(hubUrl, UriKind.Absolute, out Uri? uri) || string.IsNullOrEmpty(uri.UserInfo) || uri.UserInfo.Contains(':', StringComparison.Ordinal)
            || string.IsNullOrEmpty(uri.Host) || uri.AbsolutePath is not ("" or "/") || uri.Query.Length > 0)
        {
            throw new InvalidDataException($"hub_url '{hubUrl}' must have the form ssh://user@host or ssh://user@host:port.");
        }

        // Without an explicit key, ssh falls back to the default keys of the user, which may grant more than the relay.
        string identity = file.SshIdentity is null
            ? throw new InvalidDataException("ssh_identity is required by an ssh hub_url.")
            : ResolvePath(file.SshIdentity, baseDir);
        if (file.TokenFile is not null || file.HubCertificate is not null)
        {
            throw new InvalidDataException("token_file and hub_certificate do not apply to an ssh hub_url, which authenticates with ssh_identity.");
        }

        (FileLimits limits, int maxRequests) = ReadLimits(file.Limits);
        return new DaemonConfig(
            machineId,
            uri,
            "",
            file.SocketPath is null ? LocalSocket.DefaultPath() : ResolvePath(file.SocketPath, baseDir),
            file.DataDir is null ? DefaultDataDirectory() : ResolvePath(file.DataDir, baseDir),
            ReadRoots(file.Roots ?? [], baseDir),
            limits,
            maxRequests,
            SshIdentity: identity,
            SshKnownHosts: file.SshKnownHosts is null ? null : ResolvePath(file.SshKnownHosts, baseDir),
            SshCommand: file.SshCommand ?? "ssh",
            DesktopNotifications: file.DesktopNotifications ?? false,
            WakeFailureNotifications: file.WakeFailureNotifications ?? false,
            LogFile: file.LogFile is null ? DefaultLogFile() : ResolvePath(file.LogFile, baseDir),
            WakeRetryInterval: ReadWakeRetry(file.WakeRetrySeconds),
            WindowsNotifier: ReadWindowsNotifier(file.WindowsNotifier));
    }

    private static X509Certificate2Collection ReadCertificates(string path)
    {
        var certificates = new X509Certificate2Collection();
        try
        {
            certificates.ImportFromPemFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            throw new InvalidDataException($"hub_certificate '{path}': {ex.Message}", ex);
        }

        return certificates.Count > 0 ? certificates : throw new InvalidDataException($"hub_certificate '{path}' contains no PEM certificate.");
    }

    private static List<RootOptions> ReadRoots(List<RootConfigFile> roots, string baseDir)
    {
        var result = new List<RootOptions>();
        foreach (RootConfigFile root in roots)
        {
            string name = root.Name ?? throw new InvalidDataException("Every [[root]] requires name.");
            if (!Identifier.IsValid(name))
            {
                throw new InvalidDataException($"Root name '{name}' is invalid. Use 1 to 32 characters from a-z, 0-9 and '-'.");
            }

            if (result.Any(r => r.Name == name))
            {
                throw new InvalidDataException($"Root '{name}' is defined more than once.");
            }

            string path = root.Path ?? throw new InvalidDataException($"Root '{name}' requires path.");
            foreach (string pattern in root.DenyExtra ?? [])
            {
                try
                {
                    Glob.Parse(pattern);
                }
                catch (ArgumentException ex)
                {
                    throw new InvalidDataException($"Root '{name}': {ex.Message}", ex);
                }
            }

            result.Add(new RootOptions(
                name,
                ResolvePath(path, baseDir),
                Machines(root.Read, name, "read"),
                Machines(root.Write, name, "write"),
                root.DenyExtra ?? [])
            {
                AllowRemove = root.AllowRemove ?? false,
            });
        }

        return result;
    }

    private static List<string> Machines(List<string>? machines, string root, string key)
    {
        foreach (string machine in machines ?? [])
        {
            if (machine != FileRoot.AnyMachine && !Identifier.IsValid(machine))
            {
                throw new InvalidDataException($"Root '{root}': {key} contains '{machine}', which is neither '*' nor a machine identifier.");
            }
        }

        return machines ?? [];
    }

    private static (FileLimits Limits, int MaxRequestsPerMinute) ReadLimits(LimitsConfigFile? limits)
    {
        FileLimits result = FileLimits.Default;
        if (limits?.MaxFileBytes is long maxFileBytes)
        {
            if (maxFileBytes <= 0)
            {
                throw new InvalidDataException("limits.max_file_bytes must be positive.");
            }

            result = result with { MaxFileBytes = maxFileBytes };
        }

        int maxRequests = DefaultMaxRequestsPerMinute;
        if (limits?.MaxRequestsPerMinute is long perMinute)
        {
            if (perMinute is <= 0 or > int.MaxValue)
            {
                throw new InvalidDataException("limits.max_req_per_min must be a positive integer.");
            }

            maxRequests = (int)perMinute;
        }

        return (result, maxRequests);
    }

    /// <summary>
    /// Converts a hub base URL into the URI of the WebSocket endpoint.
    /// </summary>
    /// <exception cref="InvalidDataException">Thrown if <paramref name="hubUrl"/> is not an absolute URL with a supported scheme.</exception>
    public static Uri ToWebSocketUri(string hubUrl)
    {
        if (!Uri.TryCreate(hubUrl, UriKind.Absolute, out Uri? uri))
        {
            throw new InvalidDataException($"hub_url '{hubUrl}' is not an absolute URL.");
        }

        string scheme = uri.Scheme switch
        {
            "ws" or "http" => "ws",
            "wss" or "https" => "wss",
            _ => throw new InvalidDataException($"hub_url '{hubUrl}' must use ws, wss, http or https."),
        };

        var builder = new UriBuilder(uri)
        {
            Scheme = scheme,
            Port = uri.IsDefaultPort ? -1 : uri.Port,
            Path = uri.AbsolutePath.TrimEnd('/') + ProtocolConstants.WebSocketPath,
        };
        return builder.Uri;
    }

    /// <summary>
    /// Returns the default log path, <c>$XDG_STATE_HOME/agent-mailbox/mailboxd.log</c> or <c>~/.local/state/agent-mailbox/mailboxd.log</c>.
    /// </summary>
    internal static string DefaultLogFile()
    {
        string? stateHome = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        string baseDir = string.IsNullOrEmpty(stateHome) ? Path.Combine(Home(), ".local", "state") : stateHome;
        return Path.Combine(baseDir, "agent-mailbox", "mailboxd.log");
    }

    private static string DefaultDataDirectory()
    {
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string baseDir = string.IsNullOrEmpty(dataHome) ? Path.Combine(Home(), ".local", "share") : dataHome;
        return Path.Combine(baseDir, "agent-mailbox", "daemon");
    }

    private static WindowsNotifier ReadWindowsNotifier(string? value) => value switch
    {
        null or "powershell" => WindowsNotifier.PowerShell,
        "notify_icon" when OperatingSystem.IsWindows() => WindowsNotifier.NotifyIcon,
        "notify_icon" => throw new InvalidDataException("windows_notifier = \"notify_icon\" requires Windows. WSL uses Windows PowerShell."),
        _ => throw new InvalidDataException($"windows_notifier must be \"powershell\" or \"notify_icon\", not \"{value}\"."),
    };

    private static TimeSpan? ReadWakeRetry(long? seconds) => seconds switch
    {
        null => null,
        >= MinWakeRetrySeconds and <= MaxWakeRetrySeconds => TimeSpan.FromSeconds(seconds.Value),
        _ => throw new InvalidDataException($"wake_retry_seconds must be between {MinWakeRetrySeconds} and {MaxWakeRetrySeconds}."),
    };

    private static string ResolvePath(string path, string baseDir)
    {
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal))
        {
            path = Path.Combine(Home(), path.Length > 2 ? path[2..] : "");
        }

        return Path.GetFullPath(path, baseDir);
    }

    private static string Home() => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}
