using System.Text.Json;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the registration and execution of wake commands and <c>mailbox wait</c>, see <c>docs/Design.md</c> section 9.
/// </summary>
public sealed class WakeTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private readonly string _output = Path.Combine(Path.GetTempPath(), "mailbox-wake-" + Guid.NewGuid().ToString("N"));

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(_output);
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        _cluster.StartDaemon("ws1");
    }

    public async ValueTask DisposeAsync()
    {
        await _cluster.DisposeAsync();
        Directory.Delete(_output, recursive: true);
    }

    [Fact]
    public async Task WakeCommand_RunsOnceForMessagesInWindow_WithAgentAndCountOnly()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromSeconds(1));
        string record = Out("runs");
        await SetScriptAsync(
            record,
            "{ echo run; env; echo \"args:$*\"; } >> \"$0\"",
            "Add-Content -LiteralPath $record -Value (@('run') + (Get-ChildItem env: | ForEach-Object { $_.Name + '=' + $_.Value }) + ('args:' + ($args -join ' ')))");

        for (int i = 0; i < 3; i++)
        {
            await SendAsync($"secret subject {i}", "secret body");
        }

        await TestCluster.WaitUntilAsync(() => Task.FromResult(File.Exists(record)), "the wake command runs");
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);

        string text = await ReadSharedAsync(record);
        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        Assert.Single(lines, line => line == "run");
        Assert.Contains("MAILBOX_AGENT=codex", lines);
        Assert.Contains("MAILBOX_UNREAD=3", lines);
        Assert.Contains("args:", lines);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("claude@ws1", text, StringComparison.Ordinal);

        string log = await ReadSharedAsync(WakeLog("codex"));
        Assert.Contains("wake with 3 unread message(s)", log, StringComparison.Ordinal);
        Assert.Contains("exit code 0", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WakeCommand_NeverOverlaps_AndRunsAgainForMessagesDuringRun()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100));
        string record = Out("runs");
        await SetScriptAsync(
            record,
            "echo start >> \"$0\"; sleep 1; echo end >> \"$0\"",
            "Add-Content -LiteralPath $record -Value 'start'; Start-Sleep -Seconds 1; Add-Content -LiteralPath $record -Value 'end'");

        await SendAsync("first");
        await TestCluster.WaitUntilAsync(() => Task.FromResult(File.Exists(record)), "the first run starts");
        await SendAsync("second");
        await SendAsync("third");

        await TestCluster.WaitUntilAsync(
            async () => (await ReadLinesSharedAsync(record)).Count(line => line == "end") == 2,
            "the second run ends");
        await Task.Delay(TimeSpan.FromSeconds(1.5), TestContext.Current.CancellationToken);
        Assert.Equal(["start", "end", "start", "end"], await ReadLinesSharedAsync(record));
    }

    [Fact]
    public async Task WakeCommand_ThatCannotStart_IsLogged_AndNextMessageRunsNewCommand()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100));
        await SetAsync(Path.Combine(_output, "missing-program"));
        await SendAsync("first");
        await TestCluster.WaitUntilAsync(
            async () => File.Exists(WakeLog("codex")) && (await ReadSharedAsync(WakeLog("codex"))).Contains("could not start", StringComparison.Ordinal),
            "the failure is logged");

        string record = Out("runs");
        await SetScriptAsync(record, "echo run >> \"$0\"", "Add-Content -LiteralPath $record -Value 'run'");
        await SendAsync("second");
        await TestCluster.WaitUntilAsync(() => Task.FromResult(File.Exists(record)), "the new command runs");
    }

    [Fact]
    public async Task FailedWakeCommand_IsNotRetriedByDefault()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100));
        string record = Out("runs");
        await SetScriptAsync(record, "echo run >> \"$0\"; exit 1", "Add-Content -LiteralPath $record -Value 'run'; exit 1");

        await SendAsync("first");
        await TestCluster.WaitUntilAsync(() => Task.FromResult(File.Exists(record)), "the command runs");
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        Assert.Equal(["run"], await ReadLinesSharedAsync(record));
    }

    [Fact]
    public async Task FailedWakeCommand_IsRetriedWhileUnreadMessagesExist()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100), wakeRetry: TimeSpan.FromSeconds(1));
        string record = Out("runs");
        await SetScriptAsync(record, "echo run >> \"$0\"; exit 1", "Add-Content -LiteralPath $record -Value 'run'; exit 1");

        await SendAsync("first");
        await TestCluster.WaitUntilAsync(async () => File.Exists(record) && (await ReadLinesSharedAsync(record)).Length >= 3, "the command runs again");

        // Once the agent has read its messages, no unread message remains to wake it for.
        foreach (string id in await UnreadAsync())
        {
            Assert.Equal(0, (await _cluster.MailboxAsync("gpu2", "codex", "read", id)).ExitCode);
        }

        await Task.Delay(TimeSpan.FromSeconds(1.5), TestContext.Current.CancellationToken);
        int count = (await ReadLinesSharedAsync(record)).Length;
        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);
        Assert.Equal(count, (await ReadLinesSharedAsync(record)).Length);
        Assert.Contains("exit code 1", await ReadSharedAsync(WakeLog("codex")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedWakeCommand_IsRetriedUntilItSucceeds()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100), wakeRetry: TimeSpan.FromSeconds(1));
        string record = Out("runs");
        await SetScriptAsync(
            record,
            "echo run >> \"$0\"; test -f \"$0.ok\"",
            "Add-Content -LiteralPath $record -Value 'run'; if (Test-Path -LiteralPath ($record + '.ok')) { exit 0 } else { exit 1 }");

        await SendAsync("first");
        await TestCluster.WaitUntilAsync(() => Task.FromResult(File.Exists(record)), "the command runs");
        await File.WriteAllTextAsync(record + ".ok", "", TestContext.Current.CancellationToken);
        await TestCluster.WaitUntilAsync(
            async () => File.Exists(WakeLog("codex")) && (await ReadSharedAsync(WakeLog("codex"))).Contains("exit code 0", StringComparison.Ordinal),
            "a retry succeeds");

        int count = (await ReadLinesSharedAsync(record)).Length;
        await Task.Delay(TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);
        Assert.Equal(count, (await ReadLinesSharedAsync(record)).Length);
    }

    [Fact]
    public async Task MessageDuringRetryInterval_RunsCommandWithoutWaitingForInterval()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100), wakeRetry: TimeSpan.FromMinutes(10));
        string record = Out("runs");
        await SetScriptAsync(record, "echo run >> \"$0\"; exit 1", "Add-Content -LiteralPath $record -Value 'run'; exit 1");

        await SendAsync("first");
        await TestCluster.WaitUntilAsync(
            async () => File.Exists(WakeLog("codex")) && (await ReadSharedAsync(WakeLog("codex"))).Contains("exit code 1", StringComparison.Ordinal),
            "the first run fails");
        await SendAsync("second");
        await TestCluster.WaitUntilAsync(async () => (await ReadLinesSharedAsync(record)).Length == 2, "the second message runs the command");
        await Task.Delay(TimeSpan.FromSeconds(1.5), TestContext.Current.CancellationToken);
        Assert.Equal(2, (await ReadLinesSharedAsync(record)).Length);
    }

    [Fact]
    public async Task UnregisteredAgent_ReceivesMessagesWithoutWake()
    {
        _cluster.StartDaemon("gpu2", wakeDelay: TimeSpan.FromMilliseconds(100));
        await SendAsync("hello");
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output.Contains("hello", StringComparison.Ordinal),
            "the message arrives");
        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
        Assert.False(Directory.Exists(Path.GetDirectoryName(WakeLog("codex"))));
    }

    [Fact]
    public async Task WakeSet_KeepsArgumentsLiterally_AndSurvivesRestart()
    {
        _cluster.StartDaemon("gpu2");
        CliResult set = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--", "claude", "-p", "--resume", "id", "--as", "x y", "it's");
        Assert.Equal(0, set.ExitCode);
        Assert.Contains("command:    claude -p --resume id --as 'x y' 'it'\\''s'", set.Output, StringComparison.Ordinal);
        Assert.Contains($"directory:  {Directory.GetCurrentDirectory()}", set.Output, StringComparison.Ordinal);

        await _cluster.StopDaemonAsync("gpu2");
        _cluster.StartDaemon("gpu2");
        CliResult show = await _cluster.MailboxAsync("gpu2", "codex", "--json", "wake", "show");
        Assert.Equal(0, show.ExitCode);
        using JsonDocument json = JsonDocument.Parse(show.Output);
        Assert.Equal(["claude", "-p", "--resume", "id", "--as", "x y", "it's"],
            json.RootElement.GetProperty("command").GetProperty("arguments").EnumerateArray().Select(e => e.GetString()));

        // Another agent of the machine has its own registration.
        Assert.Contains("No wake command is registered for claude.", (await _cluster.MailboxAsync("gpu2", "claude", "wake", "show")).Output, StringComparison.Ordinal);

        CliResult clear = await _cluster.MailboxAsync("gpu2", "codex", "wake", "clear");
        Assert.Contains("Wake command removed for codex:", clear.Output, StringComparison.Ordinal);
        Assert.Contains("No wake command is registered for codex.", (await _cluster.MailboxAsync("gpu2", "codex", "wake", "show")).Output, StringComparison.Ordinal);
        Assert.Contains("No wake command is registered for codex.", (await _cluster.MailboxAsync("gpu2", "codex", "wake", "clear")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WakeSet_RejectsInvalidCommands()
    {
        _cluster.StartDaemon("gpu2");
        Assert.Equal(2, (await _cluster.MailboxAsync("gpu2", "codex", "wake", "set")).ExitCode);
        Assert.Equal(2, (await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "claude", "-p")).ExitCode);

        CliResult empty = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--", "");
        Assert.Equal(1, empty.ExitCode);
        Assert.Contains("requires a program", empty.Error, StringComparison.Ordinal);

        CliResult many = await _cluster.MailboxAsync("gpu2", "codex", ["wake", "set", "--", .. Enumerable.Repeat("a", 65)]);
        Assert.Equal(1, many.ExitCode);

        CliResult longArgument = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--", "a", new string('x', 4_097));
        Assert.Equal(1, longArgument.ExitCode);

        Assert.Contains("No wake command is registered for codex.", (await _cluster.MailboxAsync("gpu2", "codex", "wake", "show")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WakeSetFile_StoresTheContent_AndRoundTripsThroughShowJson()
    {
        _cluster.StartDaemon("gpu2");
        string directory = Path.GetFullPath(_output);
        string file = Out("wake.json");
        string[] arguments = ["codex", "queue", "--message", "line one\nline \"two\" it's", "--thread", "019a"];
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(new { arguments, working_directory = directory }), TestContext.Current.CancellationToken);

        CliResult set = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--file", file);
        Assert.Equal(0, set.ExitCode);
        Assert.Contains($"directory:  {directory}", set.Output, StringComparison.Ordinal);

        // The registration keeps the content, not the path.
        File.Delete(file);
        await _cluster.StopDaemonAsync("gpu2");
        _cluster.StartDaemon("gpu2");
        CliResult show = await _cluster.MailboxAsync("gpu2", "codex", "--json", "wake", "show");
        using JsonDocument json = JsonDocument.Parse(show.Output);
        JsonElement command = json.RootElement.GetProperty("command");
        Assert.Equal(arguments, command.GetProperty("arguments").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(directory, command.GetProperty("working_directory").GetString());

        // The command object of 'wake show --json' is a valid file, also on standard input.
        await _cluster.MailboxAsync("gpu2", "codex", "wake", "clear");
        CliResult again = await _cluster.MailboxAsync("gpu2", "codex", new StringReader(command.GetRawText()), "wake", "set", "--file", "-");
        Assert.Equal(0, again.ExitCode);
        Assert.Contains("--thread 019a", again.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WakeSetFile_UsesCurrentDirectoryIfOmitted_AndRejectsInvalidFiles()
    {
        _cluster.StartDaemon("gpu2");
        string file = Out("wake.json");
        await File.WriteAllTextAsync(file, "{\"arguments\":[\"true\"]}", TestContext.Current.CancellationToken);
        CliResult set = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--file", file);
        Assert.Equal(0, set.ExitCode);
        Assert.Contains($"directory:  {Directory.GetCurrentDirectory()}", set.Output, StringComparison.Ordinal);
        await _cluster.MailboxAsync("gpu2", "codex", "wake", "clear");

        CliResult both = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--file", file, "--", "true");
        Assert.Equal(2, both.ExitCode);
        Assert.Contains("either --file", both.Error, StringComparison.Ordinal);

        CliResult missing = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--file", Out("missing.json"));
        Assert.Equal(2, missing.ExitCode);
        Assert.Contains("Cannot read", missing.Error, StringComparison.Ordinal);

        await File.WriteAllTextAsync(file, "{\"arguments\":[\"true\"],\"shell\":true}", TestContext.Current.CancellationToken);
        CliResult unknown = await _cluster.MailboxAsync("gpu2", "codex", "wake", "set", "--file", file);
        Assert.Equal(2, unknown.ExitCode);
        Assert.Contains("Unknown key \"shell\"", unknown.Error, StringComparison.Ordinal);

        Assert.Contains("No wake command is registered for codex.", (await _cluster.MailboxAsync("gpu2", "codex", "wake", "show")).Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Wait_ReturnsImmediatelyIfUnreadMessagesExist()
    {
        _cluster.StartDaemon("gpu2");
        await SendAsync("one");
        await SendAsync("two");
        // Each message is delivered separately and the order of arrival is not fixed, therefore the test waits for both.
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "codex", "inbox")).Output is { } inbox
                && inbox.Contains("one", StringComparison.Ordinal)
                && inbox.Contains("two", StringComparison.Ordinal),
            "both messages arrive");

        CliResult wait = await _cluster.MailboxAsync("gpu2", "codex", "wait");
        Assert.Equal(0, wait.ExitCode);
        Assert.Equal("2 unread messages", wait.FirstLine);
    }

    [Fact]
    public async Task Wait_BlocksUntilMessageArrives()
    {
        _cluster.StartDaemon("gpu2");
        Task<CliResult> wait = _cluster.MailboxAsync("gpu2", "codex", "wait");
        await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);
        Assert.False(wait.IsCompleted);

        // A message for another agent of the machine does not end the wait.
        await SendAsync("for claude", to: "claude@gpu2");
        await TestCluster.WaitUntilAsync(
            async () => (await _cluster.MailboxAsync("gpu2", "claude", "inbox")).Output.Contains("for claude", StringComparison.Ordinal),
            "the message for claude arrives");
        Assert.False(wait.IsCompleted);

        await SendAsync("for codex");
        CliResult result = await wait.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("1 unread message", result.FirstLine);
    }

    private string Out(string name) => Path.Combine(_output, name);

    /// <summary>
    /// Returns the text of <paramref name="path"/> while the daemon or a wake command may still hold it open for writing.
    /// </summary>
    /// <remarks>
    /// <see cref="File.ReadAllTextAsync(string, CancellationToken)"/> denies other writers, so that on Windows it fails with a sharing violation if a
    /// writer holds the file open.
    /// </remarks>
    private static async Task<string> ReadSharedAsync(string path)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// Returns the lines of <paramref name="path"/> as <see cref="File.ReadAllLines(string)"/> does, while a writer may hold it open.
    /// </summary>
    private static async Task<string[]> ReadLinesSharedAsync(string path)
    {
        string[] lines = (await ReadSharedAsync(path)).ReplaceLineEndings("\n").Split('\n');
        return lines[^1] == "" ? lines[..^1] : lines;
    }

    private string WakeLog(string agent) => Path.Combine(_cluster.DirectoryOf("gpu2"), "data", "wake", agent + ".log");

    /// <summary>
    /// Registers a script that appends to <paramref name="record"/>: <paramref name="sh"/> with the path as <c>$0</c> on Unix,
    /// or <paramref name="powerShell"/> with the path as <c>$record</c> on Windows, which has no <c>sh</c>.
    /// </summary>
    private Task SetScriptAsync(string record, string sh, string powerShell) =>
        OperatingSystem.IsWindows()
            ? SetAsync("powershell.exe", "-NoProfile", "-NonInteractive", "-Command", $"$record = '{record.Replace("'", "''", StringComparison.Ordinal)}'; {powerShell}")
            : SetAsync("sh", "-c", sh, record);

    private async Task SetAsync(params string[] command)
    {
        CliResult set = await _cluster.MailboxAsync("gpu2", "codex", ["wake", "set", "--", .. command]);
        Assert.Equal(0, set.ExitCode);
    }

    private async Task<string[]> UnreadAsync()
    {
        CliResult inbox = await _cluster.MailboxAsync("gpu2", "codex", "inbox");
        return [.. inbox.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.Split(' ')[0]).Where(id => id.Length == 26)];
    }

    private async Task SendAsync(string subject, string body = "", string to = "codex@gpu2")
    {
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", to, "--subject", subject, "--body", body);
        Assert.Equal(0, sent.ExitCode);
    }
}
