using AgentMailbox.Daemon.Storage;
using AgentMailbox.Daemon.Wake;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Daemon.Tests.Wake;

/// <summary>
/// Tests the report of failed wake commands, see <c>docs/Design.md</c> section 9.2.
/// </summary>
/// <remarks>
/// The commands run the dotnet host, which exists on every platform that runs the tests: <c>--list-runtimes</c>
/// exits with code 0 and an unknown option exits with a non-zero code.
/// </remarks>
public sealed class WakeFailureTests : IDisposable
{
    private static readonly string Host = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } path ? path : "dotnet";

    private readonly string _dir = Directory.CreateTempSubdirectory("amb-wake-").FullName;
    private readonly DaemonStore _store;
    private readonly WakeService _wake;
    private readonly List<(string Agent, int Unread)> _reports = [];

    public WakeFailureTests()
    {
        _store = new DaemonStore(Path.Combine(_dir, "daemon.db"));
        _wake = new WakeService(_store, Path.Combine(_dir, "wake"), TimeSpan.FromMilliseconds(20), DaemonLog.Null, (agent, unread) =>
        {
            lock (_reports)
            {
                _reports.Add((agent, unread));
            }
        });
    }

    public void Dispose()
    {
        _wake.Dispose();
        _store.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private string WakeLog => Path.Combine(_dir, "wake", "codex.log");

    private void Register(params string[] arguments) => _store.SetWake("codex", new WakeCommand(arguments, _dir, DateTimeOffset.UtcNow));

    private static MailMessage Message()
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Subject = "subject",
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private int Runs() => LogLines().Count(line => line.Contains("] wake with ", StringComparison.Ordinal));

    private int Ends() => LogLines().Count(line => line.Contains("] exit code ", StringComparison.Ordinal) || line.Contains("] could not start ", StringComparison.Ordinal));

    /// <summary>
    /// Returns the lines of the wake log, or none if it does not exist. The log is opened with <see cref="FileShare.ReadWrite"/>
    /// because the daemon may still hold it open for writing, which Windows otherwise rejects.
    /// </summary>
    private List<string> LogLines()
    {
        if (!File.Exists(WakeLog))
        {
            return [];
        }

        using var stream = new FileStream(WakeLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        var lines = new List<string>();
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    private List<(string Agent, int Unread)> Reports()
    {
        lock (_reports)
        {
            return [.. _reports];
        }
    }

    /// <summary>
    /// Delivers one message and waits until the run that it triggers has ended and its outcome is recorded.
    /// </summary>
    private async Task DeliverAndRunAsync()
    {
        int ended = Ends();
        _wake.OnMessageReceived(_store.StoreIncoming(Message(), ["codex"]));
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (Ends() <= ended)
        {
            Assert.True(DateTime.UtcNow < deadline, "the wake command ends");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        // The outcome is recorded after the log line is written.
        await Task.Delay(200, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task FailedCommand_IsReportedOnceUntilARunSucceeds()
    {
        Register(Host, "--no-such-option");
        await DeliverAndRunAsync();
        Assert.Equal([("codex", 1)], Reports());

        await DeliverAndRunAsync();
        Assert.Single(Reports());

        Register(Host, "--list-runtimes");
        await DeliverAndRunAsync();
        Assert.Single(Reports());

        Register(Host, "--no-such-option");
        await DeliverAndRunAsync();
        Assert.Equal([("codex", 1), ("codex", 4)], Reports());
    }

    [Fact]
    public async Task MessageWithoutCommand_DoesNotEndSequenceOfFailures()
    {
        Register(Host, "--no-such-option");
        await DeliverAndRunAsync();

        // No command runs for this message, therefore the failure remains the last outcome.
        _store.ClearWake("codex");
        _wake.OnMessageReceived(_store.StoreIncoming(Message(), ["codex"]));
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Register(Host, "--no-such-option");
        await DeliverAndRunAsync();
        Assert.Equal([("codex", 1)], Reports());
    }

    [Fact]
    public async Task CommandThatCannotStart_IsReported()
    {
        Register(Path.Combine(_dir, "missing-program"));
        await DeliverAndRunAsync();

        Assert.Equal([("codex", 1)], Reports());
    }

    [Fact]
    public async Task SuccessfulCommand_IsNotReported()
    {
        Register(Host, "--list-runtimes");
        await DeliverAndRunAsync();
        await DeliverAndRunAsync();

        Assert.Equal(2, Runs());
        Assert.Empty(Reports());
    }

    [Fact]
    public async Task AgentWithoutCommand_IsNotReported()
    {
        _wake.OnMessageReceived(_store.StoreIncoming(Message(), ["codex"]));
        await Task.Delay(300, TestContext.Current.CancellationToken);

        Assert.Equal(0, Runs());
        Assert.Empty(Reports());
    }
}
