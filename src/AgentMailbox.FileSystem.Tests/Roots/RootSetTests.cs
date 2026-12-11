using AgentMailbox.FileSystem.Roots;

namespace AgentMailbox.FileSystem.Tests.Roots;

public sealed class RootSetTests : IDisposable
{
    private readonly TempTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private RootSet Create() => RootSet.Create([new RootOptions("repo", _tree.RootPath, ["ws1"], ["ws2"], [])]);

    [Fact]
    public void Get_AllowedMachine_ReturnsRoot()
    {
        RootSet roots = Create();
        Assert.Equal("repo", roots.Get("repo", "ws1", RootAccess.Read).Name);
        Assert.Equal("repo", roots.Get("repo", "ws2", RootAccess.Write).Name);
    }

    [Fact]
    public void Get_DeniedAndUnknown_ReportSameError()
    {
        RootSet roots = Create();
        var denied = Assert.Throws<FileSystemException>(() => roots.Get("repo", "ws3", RootAccess.Read));
        var unknown = Assert.Throws<FileSystemException>(() => roots.Get("other", "ws1", RootAccess.Read));
        Assert.Equal(FileSystemErrorCode.UnknownRoot, denied.Code);
        Assert.Equal(FileSystemErrorCode.UnknownRoot, unknown.Code);
        Assert.Equal(denied.Message.Replace("repo", "X"), unknown.Message.Replace("other", "X"));
    }

    [Fact]
    public void Get_WriteDoesNotImplyRead()
    {
        RootSet roots = Create();
        Assert.Throws<FileSystemException>(() => roots.Get("repo", "ws2", RootAccess.Read));
        Assert.Throws<FileSystemException>(() => roots.Get("repo", "ws1", RootAccess.Write));
    }

    [Fact]
    public void Get_Wildcard_AllowsAnyMachine()
    {
        RootSet roots = _tree.Roots(read: "*");
        Assert.Equal("repo", roots.Get("repo", "anything", RootAccess.Read).Name);
    }

    [Fact]
    public void Create_DuplicateName_Throws()
    {
        var options = new RootOptions("repo", _tree.RootPath, ["*"], [], []);
        Assert.Throws<ArgumentException>(() => RootSet.Create([options, options]));
    }

    [Fact]
    public void Create_MissingDirectory_Throws()
    {
        var ex = Assert.Throws<FileSystemException>(() => _tree.Roots(Path.Combine(_tree.Base, "missing")));
        Assert.Equal(FileSystemErrorCode.NotFound, ex.Code);
    }

    [Fact]
    public void Create_LinkedPath_ResolvesOnce()
    {
        string link = Path.Combine(_tree.Base, "link");
        Directory.CreateSymbolicLink(link, _tree.RootPath);
        FileRoot root = _tree.Root(link);
        // On Windows the resolved path is the final path of the directory handle, which carries the \\?\ prefix.
        string expected = OperatingSystem.IsWindows() ? @"\\?\" + _tree.RootPath : _tree.RootPath;
        Assert.Equal(expected, root.ResolvedPath);
    }
}
