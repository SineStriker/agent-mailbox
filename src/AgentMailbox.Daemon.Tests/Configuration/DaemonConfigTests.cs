using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.Daemon.Configuration;
using AgentMailbox.FileSystem.Roots;

namespace AgentMailbox.Daemon.Tests.Configuration;

public sealed class DaemonConfigTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-config-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string toml)
    {
        string path = Path.Combine(_dir, "mailboxd.toml");
        File.WriteAllText(path, toml);
        return path;
    }

    [Fact]
    public void Load_MinimalFile_ResolvesRelativePaths()
    {
        string path = Write("""
            machine_id = "gpu2"
            hub_url = "wss://hub.example.org:8765"
            token_file = "token"
            data_dir = "data"
            socket_path = "run/mailbox.sock"
            """);

        DaemonConfig config = DaemonConfig.Load(path);

        Assert.Equal("gpu2", config.MachineId);
        Assert.Equal(new Uri("wss://hub.example.org:8765/ws"), config.HubUri);
        Assert.Equal(Path.Combine(_dir, "token"), config.TokenFile);
        Assert.Equal(Path.Combine(_dir, "data"), config.DataDirectory);
        Assert.Equal(Path.Combine(_dir, "run", "mailbox.sock"), config.SocketPath);
    }

    [Fact]
    public void Load_LogFile_DefaultsToStateDirectoryAndResolvesRelativePaths()
    {
        const string Base = """
            machine_id = "ws1"
            hub_url = "wss://hub.example.org"
            token_file = "token"

            """;
        Assert.Equal(DaemonConfig.DefaultLogFile(), DaemonConfig.Load(Write(Base)).LogFile);
        Assert.EndsWith(Path.Combine("agent-mailbox", "mailboxd.log"), DaemonConfig.DefaultLogFile(), StringComparison.Ordinal);
        Assert.Equal(Path.Combine(_dir, "logs", "d.log"), DaemonConfig.Load(Write(Base + "log_file = \"logs/d.log\"\n")).LogFile);
    }

    [Fact]
    public void Load_WakeRetrySeconds_DefaultsToNoRetryAndRejectsValuesOutOfRange()
    {
        const string Base = """
            machine_id = "ws1"
            hub_url = "wss://hub.example.org"
            token_file = "token"

            """;
        Assert.Null(DaemonConfig.Load(Write(Base)).WakeRetryInterval);
        Assert.Equal(TimeSpan.FromSeconds(10), DaemonConfig.Load(Write(Base + "wake_retry_seconds = 10\n")).WakeRetryInterval);
        Assert.Equal(TimeSpan.FromDays(1), DaemonConfig.Load(Write(Base + "wake_retry_seconds = 86400\n")).WakeRetryInterval);
        foreach (string value in new[] { "9", "86401", "0", "-60" })
        {
            InvalidDataException ex = Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(Write(Base + $"wake_retry_seconds = {value}\n")));
            Assert.Contains("wake_retry_seconds", ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Load_DesktopNotifications_DefaultsToOff()
    {
        const string Base = """
            machine_id = "ws1"
            hub_url = "wss://hub.example.org"
            token_file = "token"

            """;
        Assert.False(DaemonConfig.Load(Write(Base)).DesktopNotifications);
        Assert.True(DaemonConfig.Load(Write(Base + "desktop_notifications = true\n")).DesktopNotifications);
        Assert.False(DaemonConfig.Load(Write(Base)).WakeFailureNotifications);
        Assert.True(DaemonConfig.Load(Write(Base + "wake_failure_notifications = true\n")).WakeFailureNotifications);
    }

    [Fact]
    public void Load_WindowsNotifier_DefaultsToPowerShellAndAcceptsNotifyIconOnWindowsOnly()
    {
        const string Base = """
            machine_id = "ws1"
            hub_url = "wss://hub.example.org"
            token_file = "token"

            """;
        Assert.Equal(WindowsNotifier.PowerShell, DaemonConfig.Load(Write(Base)).WindowsNotifier);
        Assert.Equal(WindowsNotifier.PowerShell, DaemonConfig.Load(Write(Base + "windows_notifier = \"powershell\"\n")).WindowsNotifier);

        string notifyIcon = Write(Base + "windows_notifier = \"notify_icon\"\n");
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(WindowsNotifier.NotifyIcon, DaemonConfig.Load(notifyIcon).WindowsNotifier);
        }
        else
        {
            Assert.Contains("requires Windows", Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(notifyIcon)).Message, StringComparison.Ordinal);
        }

        Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(Write(Base + "windows_notifier = \"toast\"\n")));
    }

    [Fact]
    public void Load_DesignExample_ReadsRootsAndLimits()
    {
        // The file layout of docs/Design.md section 11.2.
        string path = Write("""
            machine_id = "gpu2"
            hub_url = "wss://hub.example.org"
            token_file = "/var/lib/mailbox/token"

            [[root]]
            name = "repo"
            path = "/home/u/projects/foo"
            read = ["*"]
            write = ["ws1"]
            allow_rm = true

            [limits]
            max_file_bytes = 20_000_000
            """);

        DaemonConfig config = DaemonConfig.Load(path);

        Assert.Equal(new Uri("wss://hub.example.org/ws"), config.HubUri);
        Assert.Equal(20_000_000, config.Limits.MaxFileBytes);
        RootOptions root = Assert.Single(config.RootOptions);
        Assert.Equal(("repo", Path.GetFullPath("/home/u/projects/foo", _dir)), (root.Name, root.Path));
        Assert.Equal(["*"], root.Read);
        Assert.Equal(["ws1"], root.Write);
        Assert.True(root.AllowRemove);
    }

    [Fact]
    public void Load_RootDefaults_GrantNoAccess()
    {
        string path = Write("""
            machine_id = "gpu2"
            hub_url = "wss://hub"
            token_file = "token"

            [[root]]
            name = "repo"
            path = "~/projects/foo"

            [limits]
            max_req_per_min = 30
            """);

        DaemonConfig config = DaemonConfig.Load(path);

        RootOptions root = Assert.Single(config.RootOptions);
        Assert.Empty(root.Read);
        Assert.Empty(root.Write);
        Assert.False(root.AllowRemove);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "projects", "foo"), root.Path);
        Assert.Equal(30, config.MaxRequestsPerMinute);
    }

    [Theory]
    [InlineData("name = \"Repo\"\npath = \"/x\"", "invalid")]
    [InlineData("path = \"/x\"", "requires name")]
    [InlineData("name = \"repo\"", "requires path")]
    [InlineData("name = \"repo\"\npath = \"/x\"\nread = [\"WS1\"]", "neither")]
    [InlineData("name = \"repo\"\npath = \"/x\"\ndeny_extra = [\"[abc\"]", "unterminated")]
    public void Load_InvalidRoot_Throws(string table, string message)
    {
        string path = Write($"""
            machine_id = "gpu2"
            hub_url = "wss://hub"
            token_file = "token"

            [[root]]
            {table}
            """);

        var ex = Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
        Assert.Contains(message, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_DuplicateRoot_Throws()
    {
        string path = Write("""
            machine_id = "gpu2"
            hub_url = "wss://hub"
            token_file = "token"

            [[root]]
            name = "repo"
            path = "/a"

            [[root]]
            name = "repo"
            path = "/b"
            """);

        Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
    }

    [Theory]
    [InlineData("max_file_bytes = 0")]
    [InlineData("max_req_per_min = -1")]
    public void Load_InvalidLimits_Throws(string line)
    {
        string path = Write($"""
            machine_id = "gpu2"
            hub_url = "wss://hub"
            token_file = "token"

            [limits]
            {line}
            """);

        Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
    }

    [Fact]
    public void Load_MissingMachineId_Throws()
    {
        string path = Write("""
            hub_url = "wss://hub"
            token_file = "token"
            """);

        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
        Assert.Contains("machine_id", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_InvalidMachineId_Throws()
    {
        string path = Write("""
            machine_id = "../etc"
            hub_url = "wss://hub"
            token_file = "token"
            """);

        Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
    }

    [Fact]
    public void Load_MalformedToml_Throws()
    {
        string path = Write("machine_id = ");

        Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
    }

    [Theory]
    [InlineData("http://hub:8765", "ws://hub:8765/ws")]
    [InlineData("https://hub", "wss://hub/ws")]
    [InlineData("wss://example.org/mailbox/", "wss://example.org/mailbox/ws")]
    public void ToWebSocketUri_MapsSchemeAndAppendsPath(string hubUrl, string expected)
    {
        Assert.Equal(new Uri(expected), DaemonConfig.ToWebSocketUri(hubUrl));
    }

    [Theory]
    [InlineData("ftp://hub")]
    [InlineData("hub:8765")]
    [InlineData("relative/path")]
    public void ToWebSocketUri_UnsupportedUrl_Throws(string hubUrl)
    {
        Assert.Throws<InvalidDataException>(() => DaemonConfig.ToWebSocketUri(hubUrl));
    }

    [Theory]
    [InlineData("ws://hub.example.org:8765")]
    [InlineData("http://192.0.2.1:8765")]
    [InlineData("http://0.0.0.0:8765")]
    public void Load_PlaintextToRemoteHub_Throws(string hubUrl)
    {
        string path = Write($"""
            machine_id = "gpu2"
            hub_url = "{hubUrl}"
            token_file = "token"
            """);

        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
        Assert.Contains("without TLS", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("http://127.0.0.1:8765")]
    [InlineData("ws://localhost:8765")]
    [InlineData("http://[::1]:8765")]
    public void Load_PlaintextToLoopback_IsAccepted(string hubUrl)
    {
        string path = Write($"""
            machine_id = "gpu2"
            hub_url = "{hubUrl}"
            token_file = "token"
            """);

        Assert.Equal("ws", DaemonConfig.Load(path).HubUri.Scheme);
    }

    [Fact]
    public void Load_HubCertificate_ReadsRelativePath()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using X509Certificate2 certificate = new CertificateRequest("CN=hub", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddDays(1));
        File.WriteAllText(Path.Combine(_dir, "hub.crt"), certificate.ExportCertificatePem());
        string path = Write("""
            machine_id = "gpu2"
            hub_url = "https://hub"
            token_file = "token"
            hub_certificate = "hub.crt"
            """);

        DaemonConfig config = DaemonConfig.Load(path);

        Assert.Equal(certificate.Thumbprint, Assert.Single(config.HubCertificates!).Thumbprint);
        Assert.Null(DaemonConfig.Load(Write("""
            machine_id = "gpu2"
            hub_url = "https://hub"
            token_file = "token"
            """)).HubCertificates);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a certificate")]
    public void Load_HubCertificateMissingOrInvalid_Throws(string? content)
    {
        if (content is not null)
        {
            File.WriteAllText(Path.Combine(_dir, "hub.crt"), content);
        }

        string path = Write("""
            machine_id = "gpu2"
            hub_url = "https://hub"
            token_file = "token"
            hub_certificate = "hub.crt"
            """);

        InvalidDataException ex = Assert.Throws<InvalidDataException>(() => DaemonConfig.Load(path));
        Assert.Contains("hub_certificate", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_WarnsAboutUnknownKeys_AndStillLoads()
    {
        string path = Write("""
            machine_id = "ws1"
            hub_url = "https://hub.example.org:8765"
            token_file = "token"
            socket = "/tmp/misspelled.sock"

            [limits]
            max_file_bytes = 1000
            max_fle_bytes = 2000

            [[root]]
            name = "repo"
            path = "."
            read = ["*"]

            [[root]]
            name = "docs"
            path = "."
            pth = "/elsewhere"
            """);
        var warnings = new List<string>();

        DaemonConfig config = DaemonConfig.Load(path, warnings.Add);

        Assert.Equal("ws1", config.MachineId);
        Assert.Equal(
            [$"{path}: unknown key 'socket' is ignored.", $"{path}: unknown key 'limits.max_fle_bytes' is ignored.", $"{path}: unknown key 'root[2].pth' is ignored."],
            warnings);
    }

    [Fact]
    public void Load_WithKnownKeysOnly_DoesNotWarn()
    {
        string path = Write("""
            machine_id = "ws1"
            hub_url = "https://hub.example.org:8765"
            token_file = "token"
            socket_path = "/tmp/m.sock"

            [[root]]
            name = "repo"
            path = "."
            read = ["*"]
            write = []
            deny_extra = ["*.key"]
            allow_rm = true
            """);
        var warnings = new List<string>();

        DaemonConfig.Load(path, warnings.Add);

        Assert.Empty(warnings);
    }
}
