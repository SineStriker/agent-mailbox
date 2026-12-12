using System.Net.Sockets;

using AgentMailbox.Cli.Commands;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the command line parsing of <c>mailbox</c>: exit codes, option placement and values that resemble syntax.
/// </summary>
public sealed class CliUsageTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    /// <summary>
    /// Runs <c>mailbox</c> with <paramref name="args"/> after the socket option of ws1, without an agent name.
    /// </summary>
    private async Task<CliResult> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        string socket = Path.Combine(_cluster.DirectoryOf("ws1"), "mailbox.sock");
        int exitCode = await new MailboxCommands(output, error, TextReader.Null, new FakeTerminal(null))
            .RunAsync(["--socket", socket, .. args], TestContext.Current.CancellationToken);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    private static void AssertUsageError(CliResult result)
    {
        Assert.Equal(2, result.ExitCode);
        Assert.StartsWith("mailbox: ", result.Error, StringComparison.Ordinal);
        Assert.Contains("Run 'mailbox --help' for usage.", result.Error, StringComparison.Ordinal);
    }

    private async Task<string> ReadAsync(string machine, string agent, string id)
    {
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync(machine, agent, "inbox")).Output.Contains(id, StringComparison.Ordinal),
            $"the message reaches {agent}@{machine}");
        return (await _cluster.MailboxAsync(machine, agent, "read", id)).Output;
    }

    [Fact]
    public async Task Help_PrintsCommandsAndSucceeds()
    {
        foreach (string[] args in new[] { new[] { "--help" }, ["-h"] })
        {
            CliResult result = await RunAsync(args);
            Assert.Equal(0, result.ExitCode);
            foreach (string command in new[] { "send", "inbox", "read", "reply", "sent", "status", "review", "fs" })
            {
                Assert.Contains(command, result.Output, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [InlineData("fs", "write", "--help")]
    [InlineData("review", "approve", "-h")]
    public async Task CommandHelp_Succeeds(params string[] args)
    {
        CliResult result = await RunAsync(args);
        Assert.Equal(0, result.ExitCode);
        Assert.Contains("Usage:", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoCommand_ExitsWithUsageError() => Assert.Equal(2, (await RunAsync()).ExitCode);

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("--as", "claude", "inbox", "--bogus")]
    [InlineData("--as", "claude", "send", "--subject", "s", "--to")]
    [InlineData("--as", "claude", "send", "--subject", "s")]
    [InlineData("--as", "claude", "send", "--to", "codex@gpu2", "--subject", "s", "--kind", "bogus")]
    [InlineData("--as", "claude", "send", "--to", "codex@gpu2", "--subject", "s", "--body", "b", "--body-file", "f")]
    [InlineData("--as", "claude", "read")]
    [InlineData("--as", "claude", "reply", "01J0000000000000000000000A", "--all", "--sender-only", "--body", "b")]
    [InlineData("--as", "claude", "read", "a", "b")]
    [InlineData("--as", "claude", "sent", "--limit", "x")]
    [InlineData("--as", "claude", "fs", "tree", ":repo", "--depth", "0")]
    [InlineData("--as", "claude", "fs", "frobnicate", ":repo")]
    [InlineData("--as", "claude", "fs", "grep", ":repo")]
    [InlineData("--as", "claude", "fs", "sync", ":repo/a", "gpu2:repo/a", "--json")]
    [InlineData("--as", "claude", "fs", "write", ":repo/a", "--from-file", "-", "--expect", "abc")]
    [InlineData("review", "approve", "01J0000000000000000000000A", "01J0000000000000000000000B", "--subject", "s")]
    [InlineData("review", "--json")]
    [InlineData("--as", "claude", "inbox", "extra")]
    [InlineData("--as", "claude", "send", "--to", "codex@gpu2", "dsh@gpu2", "--subject", "s")]
    [InlineData("review", "reject", "01J0000000000000000000000A", "--bogus")]
    public async Task InvalidUsage_ExitsWithUsageError(params string[] args) => AssertUsageError(await RunAsync(args));

    [Fact]
    public async Task MissingAgent_ExitsWithUsageError()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("MAILBOX_AGENT") is { Length: > 0 }, "MAILBOX_AGENT is set in the test environment.");
        CliResult result = await RunAsync("inbox");
        AssertUsageError(result);
        Assert.Contains("MAILBOX_AGENT", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnreachableDaemon_ExitsWithThree()
    {
        var error = new StringWriter();
        int exitCode = await new MailboxCommands(TextWriter.Null, error, TextReader.Null)
            .RunAsync(["status", "--socket", Path.Combine(_cluster.DirectoryOf("ws1"), "missing.sock")], TestContext.Current.CancellationToken);
        Assert.Equal(3, exitCode);
        Assert.Contains("cannot connect to the daemon", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("wait")]
    [InlineData("inbox")]
    public async Task DaemonClosingTheConnection_ExitsWithThree(string command)
    {
        // A daemon that stops or restarts closes the connection of a waiting command without a response.
        string path = Path.Combine(_cluster.DirectoryOf("ws1"), "closing.sock");
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        listener.Listen();
        Task closing = Task.Run(async () =>
        {
            using Socket connection = await listener.AcceptAsync(TestContext.Current.CancellationToken);
            await connection.ReceiveAsync(new byte[4096], SocketFlags.None, TestContext.Current.CancellationToken);
        }, TestContext.Current.CancellationToken);

        var error = new StringWriter();
        int exitCode = await new MailboxCommands(TextWriter.Null, error, TextReader.Null)
            .RunAsync([command, "--as", "claude", "--socket", path], TestContext.Current.CancellationToken);
        await closing;

        Assert.Equal(3, exitCode);
        Assert.Contains("may have stopped or restarted", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--as", "claude", "inbox")]
    [InlineData("inbox", "--as", "claude")]
    [InlineData("--json", "--as", "claude", "inbox")]
    [InlineData("inbox", "--as", "claude", "--json")]
    public async Task GlobalOptions_AreAcceptedBeforeAndAfterCommand(params string[] args)
    {
        CliResult result = await RunAsync(args);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(args.Contains("--json"), result.Output.TrimStart().StartsWith('{'));
    }

    [Fact]
    public async Task To_AcceptsRepeatedAndCommaSeparatedRecipients()
    {
        CliResult sent = await RunAsync("--as", "claude", "send", "--to", "codex@gpu2,dsh@gpu2", "--to", "gemini@gpu2", "--subject", "s");
        Assert.Equal(0, sent.ExitCode);
        string message = await ReadAsync("gpu2", "gemini", sent.FirstLine);
        Assert.Contains("To:       codex@gpu2, dsh@gpu2, gemini@gpu2", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Values_ThatResembleSyntax_ArePassedLiterally()
    {
        // A leading @ would name a response file, and a leading [ a directive, in common command line parsers.
        CliResult sent = await RunAsync("--as", "claude", "send", "--to", "codex@gpu2", "--subject", "@codex [WIP] -1 point", "--body", "@notes.txt");
        Assert.Equal(0, sent.ExitCode);
        string message = await ReadAsync("gpu2", "codex", sent.FirstLine);
        Assert.Contains("Subject:  @codex [WIP] -1 point", message, StringComparison.Ordinal);
        Assert.EndsWith("\n@notes.txt", message.TrimEnd(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task BodyFile_ReadsStandardInput()
    {
        var output = new StringWriter();
        string socket = Path.Combine(_cluster.DirectoryOf("ws1"), "mailbox.sock");
        int exitCode = await new MailboxCommands(output, TextWriter.Null, new StringReader("from stdin"))
            .RunAsync(["send", "--to", "codex@gpu2", "--subject", "s", "--body-file", "-", "--as", "claude", "--socket", socket], TestContext.Current.CancellationToken);
        Assert.Equal(0, exitCode);
        Assert.EndsWith("\nfrom stdin", (await ReadAsync("gpu2", "codex", output.ToString().Trim())).TrimEnd(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Asia/Tokyo", "Tokyo Standard Time", "2026-03-04 14:06 +09:00")]
    [InlineData("America/New_York", "Eastern Standard Time", "2026-03-04 00:06 -05:00")]
    [InlineData("Asia/Kolkata", "India Standard Time", "2026-03-04 10:36 +05:30")]
    [InlineData("America/St_Johns", "Newfoundland Standard Time", "2026-03-04 01:36 -03:30")]
    public void Date_ShowsSameInstantWithOffsetOfZone(string unixZone, string windowsZone, string expected)
    {
        var time = new DateTimeOffset(2026, 3, 4, 5, 6, 0, TimeSpan.Zero);

        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? windowsZone : unixZone);
        Assert.Equal(expected, MailboxCommands.Date(time, zone));
        Assert.Equal(expected[..16] + ":00" + expected[16..], MailboxCommands.DateWithSeconds(time, zone));
    }

    [Fact]
    public void Date_OfTimeWithOtherOffset_IsConvertedToZone()
    {
        // A message created in Tokyo and read in New York shows the time of New York.
        var tokyo = new DateTimeOffset(2026, 3, 4, 14, 6, 0, TimeSpan.FromHours(9));

        TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(OperatingSystem.IsWindows() ? "Eastern Standard Time" : "America/New_York");
        Assert.Equal("2026-03-04 00:06 -05:00", MailboxCommands.Date(tokyo, zone));
    }
}
