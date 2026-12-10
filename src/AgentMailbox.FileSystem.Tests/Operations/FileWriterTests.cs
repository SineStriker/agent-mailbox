using System.Security.Cryptography;
using System.Text;

using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Paths;

namespace AgentMailbox.FileSystem.Tests.Operations;

public sealed class FileWriterTests : IDisposable
{
    private readonly TempTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private FileWriter Writer(bool allowRemove = false, string? rootPath = null, FileLimits? limits = null, params string[] denyExtra) =>
        new(_tree.WritableRoot(rootPath, allowRemove, denyExtra), limits ?? FileLimits.Default);

    private static RelativePath P(string path) => RelativePath.Parse(path);

    private static byte[] B(string content) => Encoding.UTF8.GetBytes(content);

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(B(content)));

    private static FileSystemErrorCode CodeOf(Action action) => Assert.Throws<FileSystemException>(action).Code;

    private string Content(string relative) => File.ReadAllText(Path.Combine(_tree.RootPath, relative));

    private string OutsideSecret() => File.ReadAllText(Path.Combine(_tree.OutsidePath, "secret.txt"));

    private string[] RootEntries() => Directory.GetFileSystemEntries(_tree.RootPath, "*", SearchOption.AllDirectories)
        .Select(p => Path.GetRelativePath(_tree.RootPath, p)).Order(StringComparer.Ordinal).ToArray();

    // Path escape: symbolic links.

    [Fact]
    public void Write_ThroughDirectoryLinkToOutside_IsRejected()
    {
        _tree.Link("out", _tree.OutsidePath);
        FileWriter writer = Writer(allowRemove: true);
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Write(P("out/new.txt"), B("x"), null)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Write(P("out/secret.txt"), B("x"), Sha(TempTree.Secret))));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Patch(P("out/secret.txt"), "@@ -1 +1 @@\n-x\n+y\n", null)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.CreateDirectory(P("out/d"), parents: false)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Delete(P("out/secret.txt"), null)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Move(P("out/secret.txt"), P("stolen.txt"))));
        _tree.Write("mine.txt", "m");
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Move(P("mine.txt"), P("out/planted.txt"))));
        Assert.Equal(TempTree.Secret, OutsideSecret());
        Assert.Equal(["secret.txt"], Directory.GetFileSystemEntries(_tree.OutsidePath).Select(Path.GetFileName));
    }

    [Fact]
    public void Write_FileLinkToOutside_DoesNotReplaceOrFollowLink()
    {
        _tree.Link("leak.txt", Path.Combine(_tree.OutsidePath, "secret.txt"));
        FileWriter writer = Writer(allowRemove: true);
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Write(P("leak.txt"), B("x"), Sha(TempTree.Secret))));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Write(P("leak.txt"), B("x"), null)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Delete(P("leak.txt"), null)));
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Move(P("leak.txt"), P("moved.txt"))));
        Assert.Equal(TempTree.Secret, OutsideSecret());
        Assert.NotNull(new FileInfo(Path.Combine(_tree.RootPath, "leak.txt")).LinkTarget);
    }

    [Fact]
    public void Write_DanglingLinkTarget_IsNotCreatedThroughLink()
    {
        string planted = Path.Combine(_tree.OutsidePath, "planted.txt");
        _tree.Link("dangling.txt", planted);
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.SymbolicLink, CodeOf(() => writer.Write(P("dangling.txt"), B("x"), null)));
        Assert.False(File.Exists(planted));
    }

    [Fact]
    public void Move_ToExistingLink_IsRejectedAndLinkStays()
    {
        _tree.Link("link.txt", Path.Combine(_tree.OutsidePath, "secret.txt"));
        _tree.Write("mine.txt", "m");
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => writer.Move(P("mine.txt"), P("link.txt"))));
        Assert.Equal(TempTree.Secret, OutsideSecret());
        Assert.Equal("m", Content("mine.txt"));
    }

    [Fact]
    public void Write_RootGivenThroughLink_WritesInsideResolvedRoot()
    {
        string link = Path.Combine(_tree.Base, "root-link");
        Directory.CreateSymbolicLink(link, _tree.RootPath);
        Writer(rootPath: link).Write(P("a.txt"), B("x"), null);
        Assert.Equal("x", Content("a.txt"));
    }

    [Fact]
    public void Write_HardLinkedFile_ReplacesOnlyThisName()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        _tree.Write("a.txt", "shared");
        string other = Path.Combine(_tree.OutsidePath, "hard.txt");
        Assert.Equal(0, Link(Path.Combine(_tree.RootPath, "a.txt"), other));
        Writer().Write(P("a.txt"), B("new"), Sha("shared"));
        Assert.Equal("new", Content("a.txt"));
        Assert.Equal("shared", File.ReadAllText(other));
    }

    // Path escape: parent references and rejected names, checked before any writer call.

    [Theory]
    [InlineData("../outside/secret.txt")]
    [InlineData("a/../../outside/secret.txt")]
    [InlineData("/etc/passwd")]
    public void Parse_EscapingPath_IsRejected(string path)
    {
        Assert.Equal(FileSystemErrorCode.InvalidPath, CodeOf(() => P(path)));
    }

    // Deny list.

    [Theory]
    [InlineData(".git/hooks/pre-commit")]
    [InlineData(".git/config")]
    [InlineData(".git/info/attributes")]
    [InlineData("vendor/lib/.git/hooks/post-checkout")]
    [InlineData(".GIT/hooks/pre-commit")]
    [InlineData(".Git/Config")]
    [InlineData(".ssh/authorized_keys")]
    [InlineData(".bashrc")]
    [InlineData("home/.zshenv")]
    [InlineData(".config/fish/config.fish")]
    [InlineData(".envrc")]
    [InlineData(".claude/settings.json")]
    [InlineData("sub/.codex/config.toml")]
    [InlineData("CLAUDE.md")]
    [InlineData("pkg/claude.md")]
    [InlineData("AGENTS.md")]
    [InlineData("GEMINI.md")]
    [InlineData(".mcp.json")]
    [InlineData(".vscode/settings.json")]
    [InlineData(".github/workflows/ci.yml")]
    [InlineData(".\u017Fsh/authorized_keys")]
    [InlineData(".github/wor\u212Aflows/ci.yml")]
    [InlineData(".G\u0131T/hooks/x")]
    public void Write_DeniedPath_IsRejectedWithoutTouchingFiles(string path)
    {
        RelativePath parsed = P(path);
        FileWriter writer = Writer(allowRemove: true);
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Write(parsed, B("x"), null)));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Patch(parsed, "@@ -0,0 +1 @@\n+x\n", null)));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.CreateDirectory(parsed, parents: true)));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Delete(parsed, null)));
        Assert.Empty(RootEntries());
    }

    [Theory]
    [InlineData(".git")]
    [InlineData("sub/.ssh")]
    [InlineData(".config/fish")]
    [InlineData(".github/workflows")]
    public void CreateDirectory_DeniedDirectory_IsRejected(string path)
    {
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => Writer().CreateDirectory(P(path), parents: true)));
        Assert.Empty(RootEntries());
    }

    [Fact]
    public void Move_IntoOrOutOfDeniedPath_IsRejected()
    {
        _tree.Write("hook.sh", "#!/bin/sh");
        _tree.Write(".git/HEAD", "ref");
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Move(P("hook.sh"), P(".git/hooks/pre-commit"))));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Move(P(".git/HEAD"), P("head.txt"))));
        Assert.True(File.Exists(Path.Combine(_tree.RootPath, "hook.sh")));
        Assert.True(File.Exists(Path.Combine(_tree.RootPath, ".git/HEAD")));
    }

    [Fact]
    public void Write_RootInsideDeniedDirectory_IsRejected()
    {
        string hooks = Path.Combine(_tree.RootPath, "proj", ".git", "hooks");
        Directory.CreateDirectory(hooks);
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => Writer(rootPath: hooks).Write(P("pre-commit"), B("x"), null)));
        string config = Path.Combine(_tree.RootPath, "home", ".config");
        Directory.CreateDirectory(config);
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => Writer(rootPath: config).CreateDirectory(P("fish"), parents: false)));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => Writer(rootPath: config).Write(P("fish/config.fish"), B("x"), null)));
        Assert.False(File.Exists(Path.Combine(hooks, "pre-commit")));
        Assert.False(Directory.Exists(Path.Combine(config, "fish")));
    }

    [Fact]
    public void Write_DenyExtra_RejectsMatchingRelativePath()
    {
        Directory.CreateDirectory(Path.Combine(_tree.RootPath, "src", "deploy"));
        FileWriter writer = Writer(denyExtra: ["*.service", "deploy/**"]);
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Write(P("units/app.SERVICE"), B("x"), null)));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => writer.Write(P("deploy/run.sh"), B("x"), null)));
        writer.Write(P("src/deploy/run.sh.txt"), B("x"), null);
        Assert.Equal(["src", "src/deploy", "src/deploy/run.sh.txt"], RootEntries().Select(e => e.Replace('\\', '/')));
    }

    [Fact]
    public void Write_OrdinaryPaths_AreAllowed()
    {
        FileWriter writer = Writer();
        writer.Write(P("README.md"), B("r"), null);
        writer.Write(P("gitconfig.txt"), B("g"), null);
        writer.Write(P(".gitignore"), B("i"), null);
        writer.Write(P("docs.md"), B("d"), null);
        Assert.Equal("i", Content(".gitignore"));
    }

    // Write.

    [Fact]
    public void Write_NewFile_CreatesWithoutExecutableBit()
    {
        WriteResult result = Writer().Write(P("a.txt"), B("hello"), null);
        Assert.Equal(new WriteResult("a.txt", null, Sha("hello")), result);
        Assert.Equal("hello", Content("a.txt"));
        if (!OperatingSystem.IsWindows())
        {
            UnixFileMode mode = File.GetUnixFileMode(Path.Combine(_tree.RootPath, "a.txt"));
            Assert.Equal((UnixFileMode)0, mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute));
        }
    }

    [Fact]
    public void Write_ExistingFile_RequiresMatchingHash()
    {
        _tree.Write("a.txt", "old");
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => writer.Write(P("a.txt"), B("new"), null)));
        Assert.Equal(FileSystemErrorCode.Conflict, CodeOf(() => writer.Write(P("a.txt"), B("new"), Sha("other"))));
        Assert.Equal(FileSystemErrorCode.Conflict, CodeOf(() => writer.Write(P("b.txt"), B("new"), Sha("old"))));
        Assert.Equal("old", Content("a.txt"));
        WriteResult result = writer.Write(P("a.txt"), B("new"), Sha("old").ToUpperInvariant());
        Assert.Equal(new WriteResult("a.txt", Sha("old"), Sha("new")), result);
        Assert.Equal("new", Content("a.txt"));
        Assert.Equal(["a.txt"], RootEntries());
    }

    [Fact]
    public void Write_ExistingFile_KeepsPermissions()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string path = _tree.Write("run.sh", "a");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.SetUser);
        Writer().Write(P("run.sh"), B("b"), Sha("a"));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(path));
    }

    [Fact]
    public void Write_MissingParentOrDirectoryTarget_IsRejected()
    {
        Directory.CreateDirectory(Path.Combine(_tree.RootPath, "dir"));
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.NotFound, CodeOf(() => writer.Write(P("missing/a.txt"), B("x"), null)));
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => writer.Write(P("dir"), B("x"), null)));
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => writer.Write(RelativePath.Root, B("x"), null)));
        Assert.Equal(["dir"], RootEntries());
    }

    [Fact]
    public void Write_TooLarge_IsRejected()
    {
        FileWriter writer = Writer(limits: new FileLimits(MaxWriteBytes: 4));
        Assert.Equal(FileSystemErrorCode.TooLarge, CodeOf(() => writer.Write(P("a.txt"), B("12345"), null)));
        writer.Write(P("a.txt"), B("1234"), null);
    }

    [Fact]
    public void Write_Fifo_IsRejectedWithoutBlocking()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string fifo = Path.Combine(_tree.RootPath, "pipe");
        Assert.Equal(0, MakeFifo(fifo, 0x180));
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => Writer().Write(P("pipe"), B("x"), Sha(""))));
    }

    // Patch.

    [Fact]
    public void Patch_ExactHunks_AreApplied()
    {
        _tree.Write("a.py", "one\ntwo\nthree\nfour\nfive\n");
        string patch = "--- a/a.py\n+++ b/a.py\n@@ -1,2 +1,2 @@\n-one\n+ONE\n two\n@@ -4,2 +4,3 @@\n four\n five\n+six\n";
        WriteResult result = Writer().Patch(P("a.py"), patch, null);
        Assert.Equal("ONE\ntwo\nthree\nfour\nfive\nsix\n", Content("a.py"));
        Assert.Equal(Sha("one\ntwo\nthree\nfour\nfive\n"), result.Sha256Before);
    }

    [Fact]
    public void Patch_MismatchedContextOrHash_LeavesFileUnchanged()
    {
        const string original = "one\ntwo\nthree\n";
        _tree.Write("a.txt", original);
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.PatchFailed, CodeOf(() => writer.Patch(P("a.txt"), "@@ -1,2 +1,2 @@\n one\n-TWO\n+2\n", null)));
        Assert.Equal(FileSystemErrorCode.PatchFailed, CodeOf(() => writer.Patch(P("a.txt"), "@@ -2,2 +2,2 @@\n one\n-two\n+2\n", null)));
        Assert.Equal(FileSystemErrorCode.Conflict, CodeOf(() => writer.Patch(P("a.txt"), "@@ -2 +2 @@\n-two\n+2\n", Sha("x"))));
        Assert.Equal(FileSystemErrorCode.NotFound, CodeOf(() => writer.Patch(P("b.txt"), "@@ -0,0 +1 @@\n+x\n", null)));
        Assert.Equal(original, Content("a.txt"));
        writer.Patch(P("a.txt"), "@@ -2 +2 @@\n-two\n+2\n", Sha(original));
        Assert.Equal("one\n2\nthree\n", Content("a.txt"));
    }

    [Fact]
    public void Patch_InvalidUtf8_IsRejected()
    {
        File.WriteAllBytes(Path.Combine(_tree.RootPath, "b.bin"), [0x61, 0xFF, 0x0A]);
        Assert.Equal(FileSystemErrorCode.PatchFailed, CodeOf(() => Writer().Patch(P("b.bin"), "@@ -0,0 +1 @@\n+x\n", null)));
    }

    // Directories, moves and deletions.

    [Fact]
    public void CreateDirectory_CreatesOneOrAllLevels()
    {
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.NotFound, CodeOf(() => writer.CreateDirectory(P("a/b"), parents: false)));
        writer.CreateDirectory(P("a"), parents: false);
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => writer.CreateDirectory(P("a"), parents: false)));
        writer.CreateDirectory(P("a/b/c"), parents: true);
        writer.CreateDirectory(P("a/b/c"), parents: true);
        Assert.Equal(["a", "a/b", "a/b/c"], RootEntries().Select(e => e.Replace('\\', '/')));
    }

    [Fact]
    public void Move_RegularFile_RequiresFreeDestination()
    {
        _tree.Write("a.txt", "a");
        _tree.Write("b.txt", "b");
        Directory.CreateDirectory(Path.Combine(_tree.RootPath, "dir"));
        FileWriter writer = Writer();
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => writer.Move(P("a.txt"), P("b.txt"))));
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => writer.Move(P("dir"), P("dir2"))));
        WriteResult result = writer.Move(P("a.txt"), P("dir/c.txt"));
        Assert.Equal(new WriteResult("dir/c.txt", Sha("a"), Sha("a")), result);
        Assert.Equal(["b.txt", "dir", "dir/c.txt"], RootEntries().Select(e => e.Replace('\\', '/')));
    }

    [Fact]
    public void Delete_RequiresRootPermissionAndRegularFile()
    {
        _tree.Write("a.txt", "a");
        Directory.CreateDirectory(Path.Combine(_tree.RootPath, "dir"));
        Assert.Equal(FileSystemErrorCode.Denied, CodeOf(() => Writer().Delete(P("a.txt"), null)));
        FileWriter writer = Writer(allowRemove: true);
        Assert.Equal(FileSystemErrorCode.NotAFile, CodeOf(() => writer.Delete(P("dir"), null)));
        Assert.Equal(FileSystemErrorCode.Conflict, CodeOf(() => writer.Delete(P("a.txt"), Sha("b"))));
        Assert.Equal(new WriteResult("a.txt", Sha("a"), null), writer.Delete(P("a.txt"), Sha("a")));
        Assert.Equal(["dir"], RootEntries());
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int Link(string from, string to);

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    private static extern int MakeFifo(string path, int mode);
}
