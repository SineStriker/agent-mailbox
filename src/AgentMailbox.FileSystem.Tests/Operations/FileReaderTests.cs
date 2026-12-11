using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Paths;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Text;

namespace AgentMailbox.FileSystem.Tests.Operations;

public sealed class FileReaderTests : IDisposable
{
    private readonly TempTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private FileReader Reader(FileLimits? limits = null, string? rootPath = null) => new(_tree.Root(rootPath), limits ?? FileLimits.Default);

    private static RelativePath P(string path) => RelativePath.Parse(path);

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static DirectoryListing Ls(FileReader reader, RelativePath path, int depth = 1, bool details = false) =>
        reader.List(path, depth, details, TestContext.Current.CancellationToken);

    private static SearchResult Grep(FileReader reader, RelativePath path, SearchQuery query) =>
        reader.Search(path, query, TestContext.Current.CancellationToken);

    private static FileSystemErrorCode CodeOf(Action action) => Assert.Throws<FileSystemException>(action).Code;

    // Path escape: symbolic links.

    [Fact]
    public void Read_FileLinkToOutside_IsRejected()
    {
        _tree.Link("leak.txt", Path.Combine(_tree.OutsidePath, "secret.txt"));
        FileReader reader = Reader();
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => reader.Read(P("leak.txt"), 0, 100)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => reader.ReadLines(P("leak.txt"), 1, null)));
    }

    [Fact]
    public void Read_ThroughDirectoryLinkToOutside_IsRejected()
    {
        _tree.Link("out", _tree.OutsidePath);
        FileReader reader = Reader();
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => reader.Read(P("out/secret.txt"), 0, 100)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => Ls(reader, P("out"))));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => Grep(reader, P("out"), new SearchQuery("secret"))));
    }

    [Fact]
    public void Read_NestedDirectoryLinkToOutside_IsRejected()
    {
        _tree.Write("a/b/keep.txt", "x");
        _tree.Link("a/b/out", _tree.OutsidePath);
        FileReader reader = Reader();
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => reader.Read(P("a/b/out/secret.txt"), 0, 100)));
    }

    [Fact]
    public void Read_LinkToInsideRoot_IsAlsoRejected()
    {
        _tree.Write("real.txt", "inside");
        _tree.Link("alias.txt", Path.Combine(_tree.RootPath, "real.txt"));
        _tree.Link("dir-alias", _tree.RootPath);
        FileReader reader = Reader();
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => reader.Read(P("alias.txt"), 0, 100)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => reader.Read(P("dir-alias/real.txt"), 0, 100)));
    }

    [Fact]
    public void Read_RelativeLinkEscapingRoot_IsRejected()
    {
        _tree.Link("rel.txt", "../outside/secret.txt");
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => Reader().Read(P("rel.txt"), 0, 100)));
    }

    [Fact]
    public void Stat_Link_ReportsKindWithoutFollowing()
    {
        _tree.Link("leak.txt", Path.Combine(_tree.OutsidePath, "secret.txt"));
        FileStatus status = Reader().Stat(P("leak.txt"));
        Assert.Equal(FileKind.SymbolicLink, status.Kind);
        Assert.Null(status.Size);
        Assert.Null(status.Sha256);
    }

    [Fact]
    public void List_RecursiveWithLinks_ListsLinksButDoesNotDescend()
    {
        _tree.Write("src/a.txt", "a");
        _tree.Link("src/out", _tree.OutsidePath);
        _tree.Link("src/loop", _tree.RootPath);
        DirectoryListing listing = Ls(Reader(), RelativePath.Root, depth: int.MaxValue);
        Assert.Equal(["src", "src/a.txt", "src/loop", "src/out"], listing.Entries.Select(e => e.Path));
        Assert.Equal(FileKind.SymbolicLink, listing.Entries.Single(e => e.Path == "src/out").Kind);
        Assert.Equal(FileKind.SymbolicLink, listing.Entries.Single(e => e.Path == "src/loop").Kind);
    }

    [Fact]
    public void Search_DirectoryWithLinks_DoesNotReadTargets()
    {
        _tree.Write("src/a.txt", "nothing here");
        _tree.Link("src/out", _tree.OutsidePath);
        _tree.Link("src/leak.txt", Path.Combine(_tree.OutsidePath, "secret.txt"));
        SearchResult result = Grep(Reader(), RelativePath.Root, new SearchQuery(TempTree.Secret, Literal: true));
        Assert.Empty(result.Matches);
        Assert.Equal(1, result.FilesSearched);
    }

    // Path escape: the root itself.

    [Fact]
    public void Root_LinkRetargetedAfterStartup_StillReadsResolvedDirectory()
    {
        _tree.Write("file.txt", "original root");
        string link = Path.Combine(_tree.Base, "link");
        Directory.CreateSymbolicLink(link, _tree.RootPath);
        FileReader reader = Reader(rootPath: link);
        Directory.Delete(link);
        Directory.CreateSymbolicLink(link, _tree.OutsidePath);
        Assert.Equal("original root", Encoding.UTF8.GetString(reader.Read(P("file.txt"), 0, 100).Data));
        Assert.Equal(FileSystemErrorCode.NotFound, CodeOf(() => reader.Read(P("secret.txt"), 0, 100)));
    }

    [Fact]
    public void Root_ReplacedByLinkAfterStartup_IsUnavailable()
    {
        FileReader reader = Reader();
        Directory.Move(_tree.RootPath, _tree.RootPath + ".moved");
        File.CreateSymbolicLink(_tree.RootPath, _tree.OutsidePath);
        Assert.Equal(FileSystemErrorCode.RootUnavailable, CodeOf(() => reader.Read(P("secret.txt"), 0, 100)));
        Assert.Equal(FileSystemErrorCode.RootUnavailable, CodeOf(() => Ls(reader, RelativePath.Root)));
    }

    [Fact]
    public void Root_AncestorReplacedByLinkAfterStartup_IsUnavailable()
    {
        string parent = Path.Combine(_tree.Base, "parent");
        Directory.CreateDirectory(Path.Combine(parent, "root"));
        FileReader reader = Reader(rootPath: Path.Combine(parent, "root"));
        string decoy = Path.Combine(_tree.Base, "decoy");
        Directory.CreateDirectory(Path.Combine(decoy, "root"));
        File.WriteAllText(Path.Combine(decoy, "root", "secret.txt"), TempTree.Secret);
        Directory.Move(parent, parent + ".moved");
        File.CreateSymbolicLink(parent, decoy);
        Assert.Equal(FileSystemErrorCode.RootUnavailable, CodeOf(() => reader.Read(P("secret.txt"), 0, 100)));
    }

    // Special files.

    [Fact]
    public async Task Read_Fifo_IsRejectedWithoutBlocking()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Named pipes in the file system exist on Unix only.");
        using (var mkfifo = Process.Start("mkfifo", Path.Combine(_tree.RootPath, "pipe")))
        {
            await mkfifo.WaitForExitAsync(TestContext.Current.CancellationToken);
            Assert.Equal(0, mkfifo.ExitCode);
        }

        FileReader reader = Reader();
        Task<FileSystemErrorCode> read = Task.Run(() => CodeOf(() => reader.Read(P("pipe"), 0, 100)), TestContext.Current.CancellationToken);
        FileSystemErrorCode code = await read.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal(FileSystemErrorCode.NotAFile, code);
        Assert.Equal(FileKind.Other, reader.Stat(P("pipe")).Kind);
        Assert.Equal(FileKind.Other, Ls(reader, RelativePath.Root).Entries.Single().Kind);
    }

    // Regular operations.

    [Fact]
    public void Stat_File_ReportsSizeAndHash()
    {
        _tree.Write("a.txt", "hello");
        FileStatus status = Reader().Stat(P("a.txt"));
        Assert.Equal(FileKind.File, status.Kind);
        Assert.Equal(5, status.Size);
        Assert.Equal(Sha("hello"), status.Sha256);
        Assert.NotNull(status.ModifiedAt);
    }

    [Fact]
    public void Stat_FileOverLimit_OmitsHash()
    {
        _tree.Write("big.txt", new string('x', 100));
        FileStatus status = Reader(new FileLimits(MaxFileBytes: 50)).Stat(P("big.txt"));
        Assert.Equal(100, status.Size);
        Assert.Null(status.Sha256);
    }

    [Fact]
    public void Stat_RootAndMissing()
    {
        FileReader reader = Reader();
        Assert.Equal(FileKind.Directory, reader.Stat(RelativePath.Root).Kind);
        Assert.Equal(FileSystemErrorCode.NotFound, CodeOf(() => reader.Stat(P("missing"))));
        Assert.Equal(FileSystemErrorCode.NotFound, CodeOf(() => reader.Stat(P("missing/deeper"))));
    }

    [Fact]
    public void List_Directory_ReturnsSortedEntriesWithDetails()
    {
        _tree.Write("b.txt", "bb");
        _tree.Write("a/x.txt", "x");
        DirectoryListing listing = Ls(Reader(), RelativePath.Root, details: true);
        Assert.Equal(["a", "b.txt"], listing.Entries.Select(e => e.Path));
        Assert.Equal(FileKind.Directory, listing.Entries[0].Kind);
        Assert.Null(listing.Entries[0].Size);
        Assert.Equal(2, listing.Entries[1].Size);
        Assert.False(listing.Truncated);
    }

    [Fact]
    public void List_File_IsRejected()
    {
        _tree.Write("a.txt", "a");
        Assert.Equal(FileSystemErrorCode.NotADirectory, CodeOf(() => Ls(Reader(), P("a.txt"))));
    }

    [Fact]
    public void List_Depth_LimitsLevelsAndSkipsGitDirectory()
    {
        _tree.Write("a/b/c/d.txt", "d");
        _tree.Write(".git/HEAD", "ref");
        FileReader reader = Reader();
        Assert.Equal([".git", "a", "a/b"], Ls(reader, RelativePath.Root, depth: 2).Entries.Select(e => e.Path));
        Assert.Equal(["HEAD"], Ls(reader, P(".git")).Entries.Select(e => e.Path.Split('/')[^1]));
    }

    [Fact]
    public void List_OverLimit_IsTruncated()
    {
        for (int i = 0; i < 5; i++)
        {
            _tree.Write($"f{i}.txt", "x");
        }

        DirectoryListing listing = Ls(Reader(new FileLimits(MaxEntries: 3)), RelativePath.Root);
        Assert.Equal(3, listing.Entries.Count);
        Assert.True(listing.Truncated);
    }

    [Fact]
    public void Read_Chunks_ReturnRangeAndWholeFileHash()
    {
        _tree.Write("a.txt", "0123456789");
        FileReader reader = Reader(new FileLimits(ChunkBytes: 4));
        FileChunk first = reader.Read(P("a.txt"), 0, 100);
        FileChunk last = reader.Read(P("a.txt"), 8, 100);
        FileChunk past = reader.Read(P("a.txt"), 20, 100);
        Assert.Equal("0123", Encoding.UTF8.GetString(first.Data));
        Assert.Equal("89", Encoding.UTF8.GetString(last.Data));
        Assert.Empty(past.Data);
        Assert.All([first, last, past], c => Assert.Equal(Sha("0123456789"), c.Sha256));
        Assert.All([first, last, past], c => Assert.Equal(10, c.Size));
    }

    [Fact]
    public void Read_OverLimitOrDirectory_IsRejected()
    {
        _tree.Write("big.txt", new string('x', 100));
        _tree.Write("dir/a.txt", "a");
        FileReader reader = Reader(new FileLimits(MaxFileBytes: 50));
        Assert.Equal(FileSystemErrorCode.TooLarge, CodeOf(() => reader.Read(P("big.txt"), 0, 10)));
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => reader.Read(P("dir"), 0, 10)));
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => reader.Read(RelativePath.Root, 0, 10)));
    }

    [Fact]
    public void ReadLines_Range_ReturnsLinesWithoutTerminators()
    {
        _tree.Write("a.txt", "one\r\ntwo\nthree\nfour\n");
        FileReader reader = Reader();
        LineRange range = reader.ReadLines(P("a.txt"), 2, 3);
        Assert.Equal(["two", "three"], range.Lines);
        Assert.Equal(2, range.FirstLine);
        Assert.Equal(4, range.TotalLines);
        Assert.Equal(Sha("one\r\ntwo\nthree\nfour\n"), range.Sha256);
        Assert.Equal(["four"], reader.ReadLines(P("a.txt"), 4, 100).Lines);
        Assert.Empty(reader.ReadLines(P("a.txt"), 10, null).Lines);
    }

    [Fact]
    public void ReadLines_OverChunk_IsTruncated()
    {
        _tree.Write("a.txt", "aaaa\nbbbb\ncccc\n");
        LineRange range = Reader(new FileLimits(ChunkBytes: 10)).ReadLines(P("a.txt"), 1, null);
        Assert.Equal(["aaaa", "bbbb"], range.Lines);
        Assert.True(range.Truncated);
    }

    [Fact]
    public void Search_Regex_ReturnsMatchesInOrder()
    {
        _tree.Write("src/a.py", "def load_x():\n    pass\ndef load_y():\n");
        _tree.Write("src/b.txt", "def load_z():\n");
        _tree.Write(".git/objects/x", "def load_git():\n");
        SearchResult result = Grep(Reader(), RelativePath.Root, new SearchQuery("def load_", Include: Glob.Parse("*.py")));
        Assert.Equal([("src/a.py", 1), ("src/a.py", 3)], result.Matches.Select(m => (m.Path, m.Line)));
        Assert.Equal("def load_x():", result.Matches[0].Text);
    }

    [Fact]
    public void Search_LiteralAndIgnoreCase()
    {
        _tree.Write("a.txt", "a.b\naxb\nA.B\n");
        FileReader reader = Reader();
        Assert.Equal([1], Grep(reader, P("a.txt"), new SearchQuery("a.b", Literal: true)).Matches.Select(m => m.Line));
        Assert.Equal([1, 3], Grep(reader, P("a.txt"), new SearchQuery("a.b", Literal: true, IgnoreCase: true)).Matches.Select(m => m.Line));
    }

    [Fact]
    public void Search_SkipsBinaryAndLargeFiles()
    {
        _tree.Write("bin.dat", "needle\0");
        _tree.Write("big.txt", "needle" + new string('x', 100));
        _tree.Write("ok.txt", "needle");
        SearchResult result = Grep(Reader(new FileLimits(MaxFileBytes: 50)), RelativePath.Root, new SearchQuery("needle"));
        Assert.Equal(["ok.txt"], result.Matches.Select(m => m.Path));
        Assert.Equal(1, result.FilesSearched);
        Assert.Equal(2, result.FilesSkipped);
    }

    [Fact]
    public void Search_Limits_TruncateResult()
    {
        _tree.Write("a.txt", "x\nx\nx\n");
        _tree.Write("b.txt", "x\n");
        SearchResult byMatches = Grep(Reader(new FileLimits(MaxMatches: 2)), RelativePath.Root, new SearchQuery("x"));
        Assert.Equal(2, byMatches.Matches.Count);
        Assert.True(byMatches.Truncated);
        SearchResult byBytes = Grep(Reader(new FileLimits(MaxSearchBytes: 7)), RelativePath.Root, new SearchQuery("x"));
        Assert.Equal(3, byBytes.Matches.Count);
        Assert.True(byBytes.Truncated);
    }

    [Fact]
    public void Search_LongLine_IsCut()
    {
        _tree.Write("a.txt", "x" + new string('y', 50));
        SearchResult result = Grep(Reader(new FileLimits(MaxLineChars: 10)), P("a.txt"), new SearchQuery("x"));
        Assert.Equal(10, result.Matches.Single().Text.Length);
    }

    [Fact]
    public void Search_UnsupportedPattern_Throws()
    {
        _tree.Write("a.txt", "aa");
        Assert.Throws<ArgumentException>(() => Grep(Reader(), P("a.txt"), new SearchQuery(@"(a)\1")));
    }

    [Fact]
    public void Search_CatastrophicPattern_CompletesQuickly()
    {
        _tree.Write("a.txt", new string('a', 50_000) + "!");
        var watch = Stopwatch.StartNew();
        SearchResult result = Grep(Reader(), P("a.txt"), new SearchQuery("^(a+)+$"));
        Assert.Empty(result.Matches);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Search took {watch.Elapsed}.");
    }

    [Fact]
    public void List_WithHashes_ReportsHashesWithinBudget()
    {
        _tree.Write("a.txt", "aaaa");
        _tree.Write("d/b.txt", "bbbb");
        _tree.Link("link", Path.Combine(_tree.OutsidePath, "secret.txt"));
        FileReader reader = Reader();
        DirectoryListing listing = reader.List(P("."), int.MaxValue, details: false, TestContext.Current.CancellationToken, hashes: true);
        Assert.Equal(Sha("aaaa"), listing.Entries.Single(e => e.Path == "a.txt").Sha256);
        Assert.Equal(Sha("bbbb"), listing.Entries.Single(e => e.Path == "d/b.txt").Sha256);
        Assert.Null(listing.Entries.Single(e => e.Path == "d").Sha256);
        Assert.Equal((FileKind.SymbolicLink, (string?)null), (listing.Entries.Single(e => e.Path == "link").Kind, listing.Entries.Single(e => e.Path == "link").Sha256));

        DirectoryListing limited = Reader(new FileLimits(MaxSearchBytes: 6)).List(P("."), int.MaxValue, false, TestContext.Current.CancellationToken, hashes: true);
        Assert.Equal(1, limited.Entries.Count(e => e.Sha256 is not null));
        Assert.Null(Ls(reader, P("."), depth: 5, details: true).Entries.Single(e => e.Path == "a.txt").Sha256);
    }
}

