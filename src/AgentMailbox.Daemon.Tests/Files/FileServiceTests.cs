using System.Text;

using AgentMailbox.Daemon.Files;
using AgentMailbox.Daemon.Storage;
using AgentMailbox.FileSystem;
using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Daemon.Tests.Files;

public sealed class FileServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-files-").FullName;
    private readonly string _root;

    public FileServiceTests()
    {
        _root = Directory.CreateDirectory(Path.Combine(_dir, "root")).FullName;
        File.WriteAllText(Path.Combine(_root, "a.txt"), "one\ntwo\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string AuditPath => Path.Combine(_dir, "audit.log");

    private FileService Service(int perMinute = 600, FileLimits? limits = null) => new(
        RootSet.Create([new RootOptions("repo", _root, ["ws1"], [], [])]),
        limits ?? FileLimits.Default,
        perMinute,
        new AuditLog(AuditPath, DaemonLog.Null),
        new ManualTime());

    private static Task<FileOutcome> Run(FileService service, FileQuery query, string source = "ws1") =>
        service.ExecuteAsync(source, "claude", query, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(FileOperation.List, null, null, null, null, -1, null)]
    [InlineData(FileOperation.Read, -1L, null, null, null, null, null)]
    [InlineData(FileOperation.Read, null, -1, null, null, null, null)]
    [InlineData(FileOperation.ReadLines, null, null, 0, null, null, null)]
    [InlineData(FileOperation.ReadLines, null, null, 3, 2, null, null)]
    [InlineData(FileOperation.Search, null, null, null, null, null, "")]
    [InlineData(FileOperation.Search, null, null, null, null, null, "(a")]
    public async Task InvalidParameters_AreRejected(FileOperation operation, long? offset, int? length, int? first, int? last, int? depth, string? pattern)
    {
        var query = new FileQuery("repo", "a.txt", operation, Depth: depth, Offset: offset, Length: length, FirstLine: first, LastLine: last, Pattern: pattern);
        FileOutcome outcome = await Run(Service(), operation == FileOperation.List ? query with { Path = "." } : query);
        Assert.Equal(ErrorCodes.InvalidRequest, outcome.Error);
    }

    [Fact]
    public async Task InvalidInclude_IsRejected()
    {
        FileOutcome outcome = await Run(Service(), new FileQuery("repo", ".", FileOperation.Search, Pattern: "x", Include: "[abc"));
        Assert.Equal(ErrorCodes.InvalidRequest, outcome.Error);
    }

    [Fact]
    public async Task InvalidSourceOrAgent_IsRejected()
    {
        FileService service = Service();
        Assert.Equal(ErrorCodes.InvalidRequest, (await service.ExecuteAsync("WS1", "claude", new FileQuery("repo", ".", FileOperation.List), TestContext.Current.CancellationToken)).Error);
        Assert.Equal(ErrorCodes.InvalidRequest, (await service.ExecuteAsync("ws1", "../x", new FileQuery("repo", ".", FileOperation.List), TestContext.Current.CancellationToken)).Error);
    }

    [Fact]
    public async Task OversizedJson_IsRejected()
    {
        // 700 KB of control characters fits the chunk size but becomes about 4 MB after JSON escaping.
        File.WriteAllText(Path.Combine(_root, "ctl.txt"), new string('\u0001', 700_000));
        FileOutcome outcome = await Run(Service(), new FileQuery("repo", "ctl.txt", FileOperation.ReadLines));
        Assert.Equal(ErrorCodes.TooLarge, outcome.Error);
    }

    [Fact]
    public async Task Outcomes_AreAuditedIncludingRejections()
    {
        FileService service = Service(perMinute: 1);
        Assert.Null((await Run(service, new FileQuery("repo", "a.txt", FileOperation.Stat))).Error);
        Assert.Equal(ErrorCodes.RateLimited, (await Run(service, new FileQuery("repo", "a.txt", FileOperation.Stat))).Error);
        string[] lines = File.ReadAllLines(AuditPath);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\"operation\":\"stat\"", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"sha256\":", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"result\":\"rate_limited\"", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadDefaults_ReturnWholeSmallFile()
    {
        FileOutcome outcome = await Run(Service(), new FileQuery("repo", "a.txt", FileOperation.Read));
        Assert.Equal("one\ntwo\n", Encoding.UTF8.GetString(outcome.Result!.Data!));
        Assert.Equal(8, outcome.Result.Size);
    }

    [Theory]
    [InlineData(FileSystemErrorCode.InvalidPath, ErrorCodes.InvalidPath)]
    [InlineData(FileSystemErrorCode.UnknownRoot, ErrorCodes.UnknownRoot)]
    [InlineData(FileSystemErrorCode.RootUnavailable, ErrorCodes.RootUnavailable)]
    [InlineData(FileSystemErrorCode.NotFound, ErrorCodes.NotFound)]
    [InlineData(FileSystemErrorCode.SymbolicLink, ErrorCodes.SymbolicLink)]
    [InlineData(FileSystemErrorCode.NotAFile, ErrorCodes.NotAFile)]
    [InlineData(FileSystemErrorCode.NotADirectory, ErrorCodes.NotADirectory)]
    [InlineData(FileSystemErrorCode.TooLarge, ErrorCodes.TooLarge)]
    [InlineData(FileSystemErrorCode.AccessDenied, ErrorCodes.AccessDenied)]
    [InlineData(FileSystemErrorCode.Unsupported, ErrorCodes.Unsupported)]
    [InlineData(FileSystemErrorCode.IOError, ErrorCodes.IOError)]
    public void CodeOf_MapsEveryCode(FileSystemErrorCode code, string expected)
    {
        Assert.Equal(expected, FileService.CodeOf(code));
    }

    [Fact]
    public void DefaultWriteLimit_EqualsProtocolLimit()
    {
        Assert.Equal(ProtocolConstants.MaxWriteBytes, FileLimits.Default.MaxWriteBytes);
    }

    [Fact]
    public void CodeOf_CoversEveryEnumValue()
    {
        Assert.Equal(15, Enum.GetValues<FileSystemErrorCode>().Length);
    }
}
