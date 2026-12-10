using AgentMailbox.Foundation.IO;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// Calls <see cref="NativeFiles"/> and reports its failures as <see cref="FileSystemException"/>, see
/// <c>docs/FileTool.md</c> section 4.
/// </summary>
/// <remarks>
/// The operations of this library catch <see cref="FileSystemException"/> by error code. Every
/// platform call passes through this class, therefore a <see cref="FileAccessException"/> never
/// reaches those operations or the caller of this library.
/// </remarks>
internal sealed class NativeFileAccess
{
    private static readonly Lazy<NativeFileAccess> CurrentInstance = new(() => new NativeFileAccess(Call(() => NativeFiles.Current)));

    private readonly NativeFiles _files;

    private NativeFileAccess(NativeFiles files)
    {
        _files = files;
    }

    /// <summary>
    /// Returns the implementation for the current platform.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Unsupported"/> if the platform is not supported.</exception>
    public static NativeFileAccess Current => CurrentInstance.Value;

    /// <inheritdoc cref="NativeFiles.Resolve"/>
    public string Resolve(string path) => Call(() => _files.Resolve(path));

    /// <inheritdoc cref="NativeFiles.OpenRoot"/>
    public OpenDirectory OpenRoot(string resolved) => Call(() => _files.OpenRoot(resolved));

    /// <inheritdoc cref="NativeFiles.Descend"/>
    public OpenDirectory Descend(OpenDirectory parent, string name) => Call(() => _files.Descend(parent, name));

    /// <inheritdoc cref="NativeFiles.OpenEntry"/>
    public SafeFileHandle OpenEntry(OpenDirectory parent, string name) => Call(() => _files.OpenEntry(parent, name));

    /// <inheritdoc cref="NativeFiles.CreateExclusive"/>
    public SafeFileHandle CreateExclusive(OpenDirectory parent, string name) => Call(() => _files.CreateExclusive(parent, name));

    /// <inheritdoc cref="NativeFiles.Rename"/>
    public void Rename(OpenDirectory fromParent, string from, OpenDirectory toParent, string to, bool replace) =>
        Call(() => _files.Rename(fromParent, from, toParent, to, replace));

    /// <inheritdoc cref="NativeFiles.DeleteFile"/>
    public void DeleteFile(OpenDirectory parent, string name) => Call(() => _files.DeleteFile(parent, name));

    /// <inheritdoc cref="NativeFiles.CreateDirectory"/>
    public void CreateDirectory(OpenDirectory parent, string name) => Call(() => _files.CreateDirectory(parent, name));

    /// <inheritdoc cref="NativeFiles.Flush"/>
    public void Flush(SafeFileHandle handle) => Call(() => _files.Flush(handle));

    /// <inheritdoc cref="NativeFiles.KindOf"/>
    public FileKind KindOf(SafeFileHandle handle) => ToKind(Call(() => _files.KindOf(handle)));

    /// <inheritdoc cref="NativeFiles.List"/>
    public IReadOnlyList<NativeEntry> List(OpenDirectory directory) =>
        Call(() => _files.List(directory)).Select(child => new NativeEntry(child.Name, ToKind(child.Kind))).ToList();

    private static void Call(Action action) => Call(() =>
    {
        action();
        return true;
    });

    private static T Call<T>(Func<T> function)
    {
        try
        {
            return function();
        }
        catch (FileAccessException ex)
        {
            throw new FileSystemException(ToCode(ex.Error), ex.Message);
        }
    }

    private static FileSystemErrorCode ToCode(FileAccessError error) => error switch
    {
        FileAccessError.InvalidName => FileSystemErrorCode.InvalidPath,
        FileAccessError.NotFound => FileSystemErrorCode.NotFound,
        FileAccessError.SymbolicLink => FileSystemErrorCode.SymbolicLink,
        FileAccessError.NotADirectory => FileSystemErrorCode.NotADirectory,
        FileAccessError.NotAFile => FileSystemErrorCode.NotAFile,
        FileAccessError.AlreadyExists => FileSystemErrorCode.AlreadyExists,
        FileAccessError.AccessDenied => FileSystemErrorCode.AccessDenied,
        FileAccessError.Unavailable => FileSystemErrorCode.RootUnavailable,
        FileAccessError.Unsupported => FileSystemErrorCode.Unsupported,
        _ => FileSystemErrorCode.IOError,
    };

    private static FileKind ToKind(EntryKind kind) => kind switch
    {
        EntryKind.File => FileKind.File,
        EntryKind.Directory => FileKind.Directory,
        EntryKind.SymbolicLink => FileKind.SymbolicLink,
        _ => FileKind.Other,
    };
}
