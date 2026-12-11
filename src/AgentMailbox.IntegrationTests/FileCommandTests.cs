using System.Text;

using AgentMailbox.FileSystem.Roots;

namespace AgentMailbox.IntegrationTests;

public sealed class FileCommandTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private string _gpuRoot = "";
    private string _wsRoot = "";

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        _gpuRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("gpu2"), "repo")).FullName;
        _wsRoot = Directory.CreateDirectory(Path.Combine(_cluster.DirectoryOf("ws1"), "repo")).FullName;
        Write(_gpuRoot, "src/train.py", "import torch\n\ndef load_data():\n    return 1\n");
        Write(_gpuRoot, "src/util.txt", "def load_x\n");
        Write(_gpuRoot, "README.md", "Readme\n");
        Write(_wsRoot, "src/train.py", "import torch\n\ndef load_data():\n    return 2\n");
        File.CreateSymbolicLink(Path.Combine(_gpuRoot, "out"), _cluster.DirectoryOf("gpu2"));

        _cluster.StartDaemon("gpu2", [new RootOptions("repo", _gpuRoot, ["ws1"], [], [])]);
        _cluster.StartDaemon("ws1", [new RootOptions("repo", _wsRoot, ["ws1"], [], [])]);
        foreach (string machine in new[] { "ws1", "gpu2" })
        {
            await TestCluster.WaitUntilAsync(async () => (await _cluster.MailboxAsync(machine, "probe", "status")).Output.Contains("connected: yes"), $"{machine} is connected");
        }
    }

    public ValueTask DisposeAsync() => _cluster.DisposeAsync();

    private static void Write(string root, string relative, string content)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private Task<CliResult> Fs(params string[] args) => _cluster.MailboxAsync("ws1", "claude", ["fs", .. args]);

    [Fact]
    public async Task Ls_ListsEntriesWithKindSuffixes()
    {
        CliResult result = await Fs("ls", "gpu2:repo");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(["README.md", "out@", "src/"], result.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public async Task LsLong_ShowsKindAndSize()
    {
        CliResult result = await Fs("ls", "gpu2:repo/src", "-l");
        string[] lines = result.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("-", lines[0], StringComparison.Ordinal);
        Assert.Matches(@"^- +44 \d{4}-\d{2}-\d{2} \d{2}:\d{2} [+-]\d{2}:\d{2} src/train\.py$", lines[0]);
        Assert.EndsWith("src/train.py", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tree_RespectsDepth()
    {
        CliResult all = await Fs("tree", "gpu2:repo");
        CliResult top = await Fs("tree", "gpu2:repo", "--depth", "1");
        Assert.Equal(["README.md", "out@", "src/", "src/train.py", "src/util.txt"], all.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal(3, top.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public async Task Stat_PrintsHash()
    {
        CliResult result = await Fs("stat", "gpu2:repo/README.md");
        Assert.Contains("type:     file", result.Output, StringComparison.Ordinal);
        Assert.Contains("size:     7", result.Output, StringComparison.Ordinal);
        Assert.Contains("sha256:   ", result.Output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cat_WholeFileAndLineRange()
    {
        Assert.Equal("import torch\n\ndef load_data():\n    return 1\n", (await Fs("cat", "gpu2:repo/src/train.py")).Output);
        Assert.Equal("def load_data():\n    return 1\n".ReplaceLineEndings(Environment.NewLine), (await Fs("cat", "gpu2:repo/src/train.py", "--lines", "3-")).Output);
        Assert.Equal("     3\tdef load_data():\n", (await Fs("cat", "gpu2:repo/src/train.py", "--lines", "3", "-n")).Output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task Cat_LargeFile_IsReadInChunks()
    {
        var builder = new StringBuilder();
        for (int i = 0; builder.Length < 2_500_000; i++)
        {
            builder.Append("line ").Append(i).Append('\n');
        }

        Write(_gpuRoot, "big.txt", builder.ToString());
        CliResult result = await Fs("cat", "gpu2:repo/big.txt");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal(builder.ToString(), result.Output);
    }

    [Fact]
    public async Task Cat_BinaryFile_IsRejected()
    {
        File.WriteAllBytes(Path.Combine(_gpuRoot, "data.bin"), [1, 0, 2]);
        CliResult result = await Fs("cat", "gpu2:repo/data.bin");
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("binary file", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Grep_PrintsPathLineAndText()
    {
        CliResult result = await Fs("grep", "gpu2:repo", "def LOAD_", "-i", "--glob", "*.py");
        Assert.Equal("src/train.py:3:def load_data():\n", result.Output.ReplaceLineEndings("\n"));
        // As a regular expression the pattern has an unbalanced parenthesis, therefore it succeeds only with -F.
        CliResult literal = await Fs("grep", "gpu2:repo", "load_data(", "-F");
        Assert.Equal("src/train.py:3:def load_data():\n", literal.Output.ReplaceLineEndings("\n"));
        Assert.Contains("invalid_request", (await Fs("grep", "gpu2:repo", "load_data(")).Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Diff_LocalAndRemote_PrintsUnifiedDiff()
    {
        CliResult result = await Fs("diff", ":repo/src/train.py", "gpu2:repo/src/train.py");
        Assert.Equal(0, result.ExitCode);
        Assert.Equal("--- ws1:repo/src/train.py\n+++ gpu2:repo/src/train.py\n@@ -1,4 +1,4 @@\n import torch\n \n def load_data():\n-    return 2\n+    return 1\n", result.Output);
        Assert.Equal("", (await Fs("diff", "gpu2:repo/README.md", "gpu2:repo/README.md")).Output);
    }

    [Fact]
    public async Task Errors_AreReportedWithCodes()
    {
        CliResult link = await Fs("cat", "gpu2:repo/out/token");
        Assert.Equal(1, link.ExitCode);
        Assert.Contains("symbolic_link", link.Error, StringComparison.Ordinal);

        CliResult escape = await Fs("cat", "gpu2:repo/../token");
        Assert.Equal(1, escape.ExitCode);
        Assert.Contains("invalid_path", escape.Error, StringComparison.Ordinal);

        CliResult denied = await _cluster.MailboxAsync("gpu2", "codex", "fs", "ls", "ws1:repo");
        Assert.Contains("unknown_root", denied.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ls", "repo/src")]
    [InlineData("cat", "gpu2:repo/a", "--lines", "5-3")]
    [InlineData("tree", "gpu2:repo", "--depth", "0")]
    [InlineData("diff", "gpu2:repo/a", "gpu2:repo/b", "--json")]
    [InlineData("grep", "gpu2:repo")]
    [InlineData("chmod", "gpu2:repo/a")]
    public async Task InvalidUsage_ExitsWithUsageError(params string[] args)
    {
        Assert.Equal(2, (await Fs(args)).ExitCode);
    }

    [Fact]
    public async Task Json_PrintsResponse()
    {
        CliResult result = await Fs("stat", "gpu2:repo/README.md", "--json");
        Assert.StartsWith("{\"type\":\"file\",\"result\":{\"status\":", result.Output, StringComparison.Ordinal);
    }
}
