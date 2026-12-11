using System.Net;

namespace AgentMailbox.Hub;

/// <summary>
/// Settings of a hub instance.
/// </summary>
/// <param name="DataDirectory">The directory that holds the hub database. The directory is created with mode 0700.</param>
/// <param name="Urls">The URLs Kestrel listens on, for example <c>https://0.0.0.0:8765</c>. Several URLs are separated by semicolons.</param>
/// <param name="WebRoot">The directory of the console files, or <see langword="null"/> for <see cref="DefaultWebRoot"/>.</param>
/// <param name="FileRequestTimeout">The time to wait for the target of a file request, or <see langword="null"/> for <see cref="DefaultFileRequestTimeout"/>.</param>
/// <param name="CertificatePath">The PEM file of the TLS certificate, required by <c>https</c> URLs.</param>
/// <param name="KeyPath">The PEM file of the private key of the TLS certificate.</param>
/// <param name="ReviewNotifyInterval">The interval at which the hub checks for new review items to notify, or <see langword="null"/> for <see cref="DefaultReviewNotifyInterval"/>.</param>
/// <param name="AllowHttp">Whether <c>http</c> URLs may listen on addresses other than loopback, which requires a TLS-terminating reverse proxy in front of the hub.</param>
/// <param name="AuthorizedKeysPath">The <c>authorized_keys</c> file that the console checks, or <see langword="null"/> for <c>~/.ssh/authorized_keys</c> of the current user.</param>
internal sealed record HubOptions(
    string DataDirectory,
    string Urls,
    string? WebRoot = null,
    TimeSpan? FileRequestTimeout = null,
    string? CertificatePath = null,
    string? KeyPath = null,
    bool AllowHttp = false,
    TimeSpan? ReviewNotifyInterval = null,
    string? AuthorizedKeysPath = null)
{
    /// <summary>
    /// Returns <see cref="AuthorizedKeysPath"/> or its default.
    /// </summary>
    public string AuthorizedKeysPathOrDefault => AuthorizedKeysPath ?? Relay.AuthorizedKeysFile.DefaultPath();

    /// <summary>
    /// The default of <see cref="ReviewNotifyInterval"/>.
    /// </summary>
    public static readonly TimeSpan DefaultReviewNotifyInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Returns <see cref="ReviewNotifyInterval"/> or its default.
    /// </summary>
    public TimeSpan ReviewNotifyIntervalOrDefault => ReviewNotifyInterval ?? DefaultReviewNotifyInterval;

    /// <summary>
    /// Checks the listening URLs against the TLS settings.
    /// </summary>
    /// <returns>A description of the first violation, or <see langword="null"/> if the settings are consistent.</returns>
    /// <remarks>
    /// Machine tokens, review passwords and console sessions cross the hub connection, therefore plain HTTP is
    /// accepted only on loopback addresses unless <see cref="AllowHttp"/> states that a reverse proxy provides TLS.
    /// </remarks>
    public string? Validate()
    {
        if ((CertificatePath is null) != (KeyPath is null))
        {
            return "--certificate and --key must be given together.";
        }

        bool https = false;
        foreach (string url in Urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int separator = url.IndexOf("://", StringComparison.Ordinal);
            string scheme = separator < 0 ? "" : url[..separator].ToLowerInvariant();
            if (scheme is not ("http" or "https"))
            {
                return $"The URL '{url}' must start with http:// or https://.";
            }

            if (scheme == "https")
            {
                https = true;
                if (CertificatePath is null)
                {
                    return $"The URL '{url}' requires --certificate and --key.";
                }
            }
            else if (!AllowHttp && !IsLoopback(HostOf(url[(separator + 3)..])))
            {
                return $"The URL '{url}' listens without TLS on an address other than loopback, which exposes tokens and review passwords. "
                    + "Use https with --certificate and --key, or pass --allow-http if a reverse proxy in front of the hub provides TLS.";
            }
        }

        return CertificatePath is not null && !https ? "--certificate requires at least one https URL." : null;
    }

    private static string HostOf(string authority)
    {
        int end = authority.IndexOf('/', StringComparison.Ordinal);
        string hostPort = end < 0 ? authority : authority[..end];
        if (hostPort.StartsWith('['))
        {
            int close = hostPort.IndexOf(']', StringComparison.Ordinal);
            return close < 0 ? hostPort : hostPort[1..close];
        }

        int colon = hostPort.LastIndexOf(':');
        return colon < 0 ? hostPort : hostPort[..colon];
    }

    private static bool IsLoopback(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out IPAddress? address) && IPAddress.IsLoopback(address));

    /// <summary>
    /// The default of <see cref="FileRequestTimeout"/>. It is shorter than the timeout of the daemon,
    /// therefore the requesting daemon receives <c>timeout</c> rather than no answer.
    /// </summary>
    public static readonly TimeSpan DefaultFileRequestTimeout = TimeSpan.FromSeconds(45);

    /// <summary>
    /// Returns the default directory of the console files, <c>wwwroot</c> next to the hub executable.
    /// </summary>
    /// <remarks>
    /// The directory is resolved against the executable rather than the working directory, so that an
    /// installed hub serves its own console from any working directory.
    /// </remarks>
    public static string DefaultWebRoot => Path.Combine(AppContext.BaseDirectory, "wwwroot");

    /// <summary>
    /// The default listening URL.
    /// </summary>
    public const string DefaultUrls = "http://127.0.0.1:8765";

    /// <summary>
    /// Returns the default data directory, <c>$XDG_DATA_HOME/agent-mailbox/hub</c> or <c>~/.local/share/agent-mailbox/hub</c>.
    /// </summary>
    public static string DefaultDataDirectory()
    {
        string? dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        string baseDir = string.IsNullOrEmpty(dataHome)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share")
            : dataHome;
        return Path.Combine(baseDir, "agent-mailbox", "hub");
    }

    /// <summary>
    /// Returns the path of the hub database inside <see cref="DataDirectory"/>.
    /// </summary>
    public string DatabasePath => Path.Combine(DataDirectory, "hub.db");

    /// <summary>
    /// Returns the path of the local socket that <c>mailbox-hub relay</c> connects to, see <c>docs/Design.md</c> section 10.
    /// </summary>
    public string RelaySocketPath => Path.Combine(DataDirectory, "hub.sock");
}
