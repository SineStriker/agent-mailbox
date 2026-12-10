using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// Implements <see cref="NativeFiles"/> on Windows with <c>CreateFileW</c> and <c>FILE_FLAG_OPEN_REPARSE_POINT</c>.
/// </summary>
/// <remarks>
/// <para>
/// Windows has no equivalent of <c>openat</c> in its documented API. Each component is opened by its
/// full path with the <c>\\?\</c> prefix, which disables the normalization of device names, trailing
/// dots and trailing spaces. Every directory on the path stays open without delete sharing until the
/// operation ends, therefore no component can be renamed or replaced between its check and the
/// opening of the next component.
/// </para>
/// <para>
/// <c>FILE_FLAG_OPEN_REPARSE_POINT</c> opens a reparse point itself instead of its target, and an
/// opened handle with the reparse point attribute is rejected. Symbolic links, junctions and mount
/// points are therefore not followed.
/// </para>
/// <para>
/// This implementation has not been run on Windows. The development machine provides no Windows .NET SDK.
/// </para>
/// </remarks>
internal sealed partial class WindowsNativeFiles : NativeFiles
{
    private const uint GenericRead = 0x80000000;
    private const uint ShareRead = 0x1;
    private const uint ShareWrite = 0x2;
    private const uint ShareDelete = 0x4;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;

    private const uint DiskFileType = 1;
    private const uint GenericWrite = 0x40000000;
    private const uint CreateNew = 1;
    private const uint NormalAttribute = 0x80;
    private const uint ReplaceExisting = 0x1;
    private const uint WriteThrough = 0x8;
    private const int FileExistsError = 80;
    private const int AlreadyExistsError = 183;

    private const int FileNotFoundError = 2;
    private const int PathNotFoundError = 3;
    private const int AccessDeniedError = 5;
    private const int SharingViolationError = 32;
    private const int InvalidNameError = 123;

    /// <inheritdoc />
    public override string Resolve(string path)
    {
        // This opening follows links, and the final path of the handle is the resolved path.
        using SafeFileHandle handle = Create(Extended(Path.GetFullPath(path)), BackupSemantics, ShareRead | ShareWrite, path);
        return FinalPath(handle);
    }

    /// <inheritdoc />
    protected override OpenDirectory OpenVolume(string volume)
    {
        SafeFileHandle handle = Create(Extended(volume), BackupSemantics | OpenReparsePoint, ShareRead | ShareWrite, volume);
        return new OpenDirectory(handle, Extended(volume));
    }

    /// <inheritdoc />
    public override OpenDirectory Descend(OpenDirectory parent, string name)
    {
        string path = parent.Path.TrimEnd('\\') + "\\" + name;
        SafeFileHandle handle = Create(path, BackupSemantics | OpenReparsePoint, ShareRead | ShareWrite, name);
        try
        {
            FileAttributes attributes = File.GetAttributes(handle);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw LinkError(name);
            }

            if ((attributes & FileAttributes.Directory) == 0)
            {
                throw new FileSystemException(FileSystemErrorCode.NotADirectory, $"'{name}' is not a directory.");
            }
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        var child = new OpenDirectory(handle, path, [.. parent.Ancestors, parent.Handle]);
        parent.Transfer();
        return child;
    }

    /// <inheritdoc />
    public override SafeFileHandle OpenEntry(OpenDirectory parent, string name)
    {
        string path = parent.Path.TrimEnd('\\') + "\\" + name;
        SafeFileHandle handle = Create(path, BackupSemantics | OpenReparsePoint, ShareRead | ShareWrite | ShareDelete, name);
        try
        {
            if ((File.GetAttributes(handle) & FileAttributes.ReparsePoint) != 0)
            {
                throw LinkError(name);
            }
        }
        catch
        {
            handle.Dispose();
            throw;
        }

        return handle;
    }

    /// <inheritdoc />
    public override IReadOnlyList<NativeEntry> List(OpenDirectory directory)
    {
        // Enumeration by path is safe because the directory and its ancestors stay open without delete sharing.
        var options = new EnumerationOptions
        {
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
        };

        try
        {
            return new DirectoryInfo(directory.Path)
                .EnumerateFileSystemInfos("*", options)
                .Select(info => new NativeEntry(info.Name, KindOf(info.Attributes)))
                .ToList();
        }
        catch (UnauthorizedAccessException)
        {
            throw new FileSystemException(FileSystemErrorCode.AccessDenied, "Access to the directory is denied.");
        }
        catch (IOException ex)
        {
            throw new FileSystemException(FileSystemErrorCode.IOError, $"Cannot list the directory: {ex.Message}");
        }
    }

    /// <inheritdoc />
    public override SafeFileHandle CreateExclusive(OpenDirectory parent, string name)
    {
        // CREATE_NEW fails for any existing entry, including a reparse point, and does not follow it.
        return Create(Child(parent, name), GenericWrite, CreateNew, NormalAttribute | OpenReparsePoint, 0, name);
    }

    /// <inheritdoc />
    public override void Rename(OpenDirectory fromParent, string from, OpenDirectory toParent, string to, bool replace)
    {
        // The ancestors of both paths stay open without delete sharing, therefore the paths cannot be redirected.
        if (!MoveFileEx(Child(fromParent, from), Child(toParent, to), (replace ? ReplaceExisting : 0) | WriteThrough))
        {
            throw Error(Marshal.GetLastPInvokeError(), to);
        }
    }

    /// <inheritdoc />
    public override void DeleteFile(OpenDirectory parent, string name)
    {
        if (!DeleteFileW(Child(parent, name)))
        {
            throw Error(Marshal.GetLastPInvokeError(), name);
        }
    }

    /// <inheritdoc />
    public override void CreateDirectory(OpenDirectory parent, string name)
    {
        if (!CreateDirectoryW(Child(parent, name), 0))
        {
            throw Error(Marshal.GetLastPInvokeError(), name);
        }
    }

    /// <inheritdoc />
    public override void Flush(SafeFileHandle handle)
    {
        // FlushFileBuffers requires write access. Directory handles are opened for reading only and are skipped.
        if (!FlushFileBuffers(handle) && Marshal.GetLastPInvokeError() != AccessDeniedError)
        {
            throw Error(Marshal.GetLastPInvokeError(), ".");
        }
    }

    private static string Child(OpenDirectory parent, string name) => parent.Path.TrimEnd('\\') + "\\" + name;

    /// <inheritdoc />
    public override FileKind KindOf(SafeFileHandle handle)
    {
        // A disk file has the file type FILE_TYPE_DISK. Pipes and character devices are reported as other.
        if (GetFileType(handle) != DiskFileType)
        {
            return FileKind.Other;
        }

        return KindOf(File.GetAttributes(handle));
    }

    private static FileKind KindOf(FileAttributes attributes)
    {
        if ((attributes & FileAttributes.ReparsePoint) != 0)
        {
            return FileKind.SymbolicLink;
        }

        if ((attributes & FileAttributes.Directory) != 0)
        {
            return FileKind.Directory;
        }

        return (attributes & FileAttributes.Device) != 0 ? FileKind.Other : FileKind.File;
    }

    private static string Extended(string path) => path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path
        : path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..]
        : @"\\?\" + path;

    private static SafeFileHandle Create(string path, uint flags, uint share, string name) =>
        Create(path, GenericRead, OpenExisting, flags, share, name);

    private static SafeFileHandle Create(string path, uint access, uint disposition, uint flags, uint share, string name)
    {
        SafeFileHandle handle = CreateFile(path, access, share, 0, disposition, flags, 0);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw Error(error, name);
        }

        return handle;
    }

    private static FileSystemException Error(int error, string name) => error switch
    {
        FileNotFoundError or PathNotFoundError => new FileSystemException(FileSystemErrorCode.NotFound, $"'{name}' does not exist."),
        AccessDeniedError => new FileSystemException(FileSystemErrorCode.AccessDenied, $"Access to '{name}' is denied."),
        SharingViolationError => new FileSystemException(FileSystemErrorCode.IOError, $"'{name}' is in use by another process."),
        InvalidNameError => new FileSystemException(FileSystemErrorCode.InvalidPath, $"'{name}' is not a valid name."),
        FileExistsError or AlreadyExistsError => new FileSystemException(FileSystemErrorCode.AlreadyExists, $"'{name}' already exists."),
        _ => new FileSystemException(FileSystemErrorCode.IOError, $"Cannot access '{name}': {Marshal.GetPInvokeErrorMessage(error)}"),
    };

    private static unsafe string FinalPath(SafeFileHandle handle)
    {
        var buffer = new char[1024];
        while (true)
        {
            uint length;
            fixed (char* pointer = buffer)
            {
                length = GetFinalPathNameByHandle(handle, pointer, (uint)buffer.Length, 0);
            }

            if (length == 0)
            {
                throw new FileSystemException(FileSystemErrorCode.IOError,
                    $"Cannot resolve the root: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}");
            }

            if (length < buffer.Length)
            {
                return new string(buffer, 0, (int)length);
            }

            buffer = new char[length];
        }
    }

    private static FileSystemException LinkError(string name) =>
        new(FileSystemErrorCode.SymbolicLink, $"'{name}' is a symbolic link or another reparse point, which file operations do not follow.");

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFile(string path, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", EntryPoint = "MoveFileExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MoveFileEx(string from, string to, uint flags);

    [LibraryImport("kernel32.dll", EntryPoint = "DeleteFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteFileW(string path);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateDirectoryW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateDirectoryW(string path, nint security);

    [LibraryImport("kernel32.dll", EntryPoint = "FlushFileBuffers", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlushFileBuffers(SafeFileHandle handle);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFileType")]
    private static partial uint GetFileType(SafeFileHandle handle);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandle(SafeFileHandle handle, char* buffer, uint length, uint flags);
}
