using System.Text;

using AgentMailbox.FileSystem.Native;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Tests.Native;

public sealed class UnixNativeFilesTests : IDisposable
{
    private readonly TempTree _tree = new();

    public void Dispose() => _tree.Dispose();

    private static string ReadAll(SafeFileHandle handle)
    {
        var buffer = new byte[256];
        int read = RandomAccess.Read(handle, buffer, 0);
        return Encoding.UTF8.GetString(buffer, 0, read);
    }

    [Fact]
    public void Descend_DirectorySwappedForLinkAfterOpening_KeepsOriginalDirectory()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows prevents the rename while the handle is open.");
        _tree.Write("dir/file.txt", "original");
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory dir = native.Descend(native.OpenRoot(_tree.RootPath), "dir");

        // Between the opening of the directory and the opening of the file, the directory is replaced
        // by a link to a directory outside the root that contains a file with the same name.
        Directory.Move(Path.Combine(_tree.RootPath, "dir"), Path.Combine(_tree.RootPath, "moved"));
        File.WriteAllText(Path.Combine(_tree.OutsidePath, "file.txt"), TempTree.Secret);
        File.CreateSymbolicLink(Path.Combine(_tree.RootPath, "dir"), _tree.OutsidePath);

        using SafeFileHandle file = native.OpenEntry(dir, "file.txt");
        Assert.Equal("original", ReadAll(file));
    }

    [Fact]
    public void Descend_Transfers_ParentDisposeHasNoEffect()
    {
        _tree.Write("dir/file.txt", "x");
        NativeFiles native = NativeFiles.Current;
        OpenDirectory root = native.OpenRoot(_tree.RootPath);
        using OpenDirectory dir = native.Descend(root, "dir");
        root.Dispose();
        Assert.False(dir.Handle.IsClosed);
        Assert.Equal(["file.txt"], native.List(dir).Select(e => e.Name));
    }

    [Fact]
    public void Descend_Failure_LeavesParentOpen()
    {
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        Assert.Throws<FileSystemException>(() => native.Descend(root, "missing"));
        Assert.False(root.Handle.IsClosed);
        Assert.Empty(native.List(root));
    }

    [Fact]
    public void Descend_File_IsNotADirectory()
    {
        _tree.Write("a.txt", "x");
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        Assert.Equal(FileSystemErrorCode.NotADirectory, Assert.Throws<FileSystemException>(() => native.Descend(root, "a.txt")).Code);
    }

    [Fact]
    public void List_ReportsKindsWithoutFollowing()
    {
        _tree.Write("dir/a.txt", "x");
        _tree.Write("file.txt", "x");
        _tree.Link("link", _tree.OutsidePath);
        _tree.Link("dangling", Path.Combine(_tree.Base, "missing"));
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        Dictionary<string, FileKind> kinds = native.List(root).ToDictionary(e => e.Name, e => e.Kind);
        Assert.Equal(FileKind.Directory, kinds["dir"]);
        Assert.Equal(FileKind.File, kinds["file.txt"]);
        Assert.Equal(FileKind.SymbolicLink, kinds["link"]);
        Assert.Equal(FileKind.SymbolicLink, kinds["dangling"]);
        Assert.Equal(4, kinds.Count);
    }

    private static FileSystemErrorCode CodeOf(Action action) => Assert.Throws<FileSystemException>(action).Code;

    [Fact]
    public void CreateExclusive_ExistingFileOrLink_IsRejectedWithoutFollowing()
    {
        _tree.Write("a.txt", "keep");
        string planted = Path.Combine(_tree.OutsidePath, "planted.txt");
        _tree.Link("dangling", planted);
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => native.CreateExclusive(root, "a.txt").Dispose()));
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => native.CreateExclusive(root, "dangling").Dispose()));
        Assert.False(File.Exists(planted));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(_tree.RootPath, "a.txt")));
    }

    [Fact]
    public void Rename_WithoutReplace_KeepsExistingDestination()
    {
        _tree.Write("a.txt", "a");
        _tree.Write("b.txt", "b");
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => native.Rename(root, "a.txt", root, "b.txt", replace: false)));
        Assert.Equal("b", File.ReadAllText(Path.Combine(_tree.RootPath, "b.txt")));
        native.Rename(root, "a.txt", root, "b.txt", replace: true);
        Assert.Equal("a", File.ReadAllText(Path.Combine(_tree.RootPath, "b.txt")));
        Assert.False(File.Exists(Path.Combine(_tree.RootPath, "a.txt")));
    }

    [Fact]
    public void Rename_OverLink_ReplacesLinkNotTarget()
    {
        _tree.Write("a.txt", "a");
        _tree.Link("link", Path.Combine(_tree.OutsidePath, "secret.txt"));
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        native.Rename(root, "a.txt", root, "link", replace: true);
        Assert.Equal(TempTree.Secret, File.ReadAllText(Path.Combine(_tree.OutsidePath, "secret.txt")));
        Assert.Null(new FileInfo(Path.Combine(_tree.RootPath, "link")).LinkTarget);
    }

    [Fact]
    public void DeleteFileAndCreateDirectory_DoNotFollowLinks()
    {
        Directory.CreateDirectory(Path.Combine(_tree.RootPath, "dir"));
        _tree.Link("out", _tree.OutsidePath);
        NativeFiles native = NativeFiles.Current;
        using OpenDirectory root = native.OpenRoot(_tree.RootPath);
        Assert.Throws<FileSystemException>(() => native.DeleteFile(root, "dir"));
        Assert.True(Directory.Exists(Path.Combine(_tree.RootPath, "dir")));
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => native.CreateDirectory(root, "dir")));
        Assert.Equal(FileSystemErrorCode.AlreadyExists, CodeOf(() => native.CreateDirectory(root, "out")));
        native.DeleteFile(root, "out");
        Assert.True(File.Exists(Path.Combine(_tree.OutsidePath, "secret.txt")));
    }
}

