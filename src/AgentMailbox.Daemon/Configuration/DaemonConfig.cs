using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Local;

using Tomlyn;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The validated daemon configuration.
/// </summary>
/// <param name="MachineId">The machine identifier registered on the hub.</param>
/// <param name="HubUri">The WebSocket URI of the hub endpoint.</param>
/// <param name="TokenFile">The absolute path of the token file.</param>
/// <param name="SocketPath">The absolute path of the local socket.</param>
/// <param name="DataDirectory">The absolute path of the data directory.</param>
internal sealed record DaemonConfig(string MachineId, Uri HubUri, string TokenFile, string SocketPath, string DataDirectory)
{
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
    /// <exception cref="InvalidDataException">Thrown if the file is malformed or a required value is missing or invalid.</exception>
    public static DaemonConfig Load(string path)
    {
        string text = File.ReadAllText(path);
        DaemonConfigFile file;
        try
        {
            file = TomlSerializer.Deserialize(text, DaemonTomlContext.Default.DaemonConfigFile)
                ?? throw new InvalidDataException("The configuration file is empty.");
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
        string tokenFile = file.TokenFile ?? throw new InvalidDataException("token_file is required.");
        return new DaemonConfig(
            machineId,
            ToWebSocketUri(hubUrl),
            ResolvePath(tokenFile, baseDir),
            file.SocketPath is null ? LocalSocket.DefaultPath() : ResolvePath(file.SocketPath, baseDir),
            file.DataDir is null ? DefaultDataDirectory() : ResolvePath(file.DataDir, baseDir));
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

    private static string DefaultDataDirectory()
    {
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string baseDir = string.IsNullOrEmpty(dataHome) ? Path.Combine(Home(), ".local", "share") : dataHome;
        return Path.Combine(baseDir, "agent-mailbox", "daemon");
    }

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
