using AgentMailbox.Daemon.Configuration;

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
            hub_url = "ws://hub.example.org:8765"
            token_file = "token"
            data_dir = "data"
            socket_path = "run/mailbox.sock"
            """);

        DaemonConfig config = DaemonConfig.Load(path);

        Assert.Equal("gpu2", config.MachineId);
        Assert.Equal(new Uri("ws://hub.example.org:8765/ws"), config.HubUri);
        Assert.Equal(Path.Combine(_dir, "token"), config.TokenFile);
        Assert.Equal(Path.Combine(_dir, "data"), config.DataDirectory);
        Assert.Equal(Path.Combine(_dir, "run", "mailbox.sock"), config.SocketPath);
    }

    [Fact]
    public void Load_SectionsOfLaterMilestones_AreAccepted()
    {
        // The file layout of docs/Design.md section 11.2 contains sections that M1 does not read.
        string path = Write("""
            machine_id = "gpu2"
            hub_url = "wss://hub.example.org"
            token_file = "/var/lib/mailbox/token"

            [[root]]
            name = "repo"
            path = "/home/u/projects/foo"
            read = ["*"]
            write = ["ws1"]

            [limits]
            max_file_bytes = 20_000_000
            """);

        DaemonConfig config = DaemonConfig.Load(path);

        Assert.Equal(new Uri("wss://hub.example.org/ws"), config.HubUri);
    }

    [Fact]
    public void Load_MissingMachineId_Throws()
    {
        string path = Write("""
            hub_url = "ws://hub"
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
            hub_url = "ws://hub"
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
}
