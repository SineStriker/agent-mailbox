using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// Implements <see cref="NativeFiles"/> on Linux and macOS with <c>openat</c> and <c>O_NOFOLLOW</c>.
/// </summary>
/// <remarks>
/// Only the fixed parameters of the variadic functions <c>open</c> and <c>openat</c> are passed. The
/// optional mode parameter is read only with <c>O_CREAT</c>, which is never used, and passing it would
/// break the calling convention of variadic functions on Apple arm64.
/// </remarks>
internal sealed partial class UnixNativeFiles : NativeFiles
{
    private const int NotFoundError = 2;
    private const int AccessError = 13;
    private const int ExistsError = 17;
    private const int InvalidArgumentError = 22;
    private const int NotDirectoryError = 20;
    private const int IsDirectoryError = 21;
    private const int WriteOnly = 0x1;
    private const int NewFileMode = 0x1B6;
    private const int NewDirectoryMode = 0x1FF;
    private const uint LinuxNoReplace = 0x1;
    private const uint MacNoReplace = 0x4;

    private const int EmptyPathFlag = 0x1000;
    private const uint TypeMask = 0x1;
    private const int TypeBits = 0xF000;
    private const int RegularMode = 0x8000;
    private const int DirectoryMode = 0x4000;
    private const int LinkMode = 0xA000;

    private const byte DirectoryType = 4;
    private const byte RegularType = 8;
    private const byte LinkType = 10;
    private const byte UnknownType = 0;

    private readonly UnixPlatform _platform;

    /// <summary>
    /// Initializes the implementation with the constants of the current platform.
    /// </summary>
    public UnixNativeFiles(UnixPlatform platform)
    {
        _platform = platform;
    }

    /// <inheritdoc />
    public override unsafe string Resolve(string path)
    {
        nint resolved = RealPath(Path.GetFullPath(path), 0);
        if (resolved == 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), path);
        }

        try
        {
            return Marshal.PtrToStringUTF8(resolved) ?? throw new FileSystemException(FileSystemErrorCode.IOError, $"Cannot resolve '{path}'.");
        }
        finally
        {
            // realpath allocates the result with malloc, and NativeMemory.Free calls free on Unix.
            NativeMemory.Free((void*)resolved);
        }
    }

    /// <inheritdoc />
    protected override OpenDirectory OpenVolume(string volume)
    {
        int fd = Open(volume, _platform.Directory | _platform.CloseOnExec);
        return new OpenDirectory(Check(fd, volume, expectDirectory: true), volume);
    }

    /// <inheritdoc />
    public override OpenDirectory Descend(OpenDirectory parent, string name)
    {
        int fd = OpenAt(Descriptor(parent.Handle), name, _platform.Directory | _platform.NoFollow | _platform.CloseOnExec);
        if (fd < 0 && Marshal.GetLastPInvokeError() == NotDirectoryError)
        {
            // Linux reports ENOTDIR instead of ELOOP for a symbolic link opened with O_DIRECTORY and
            // O_NOFOLLOW. A second opening without O_DIRECTORY distinguishes a link from a file.
            using SafeFileHandle entry = OpenEntry(parent, name);
            throw new FileSystemException(FileSystemErrorCode.NotADirectory, $"'{name}' is not a directory.");
        }

        var child = new OpenDirectory(Check(fd, name, expectDirectory: true), Path.Combine(parent.Path, name));

        // The descriptor of the child does not depend on the parent, therefore the parent is closed at once.
        parent.Dispose();
        parent.Transfer();
        return child;
    }

    /// <inheritdoc />
    public override SafeFileHandle OpenEntry(OpenDirectory parent, string name)
    {
        int fd = OpenAt(Descriptor(parent.Handle), name, _platform.NoFollow | _platform.NonBlock | _platform.CloseOnExec);
        return Check(fd, name, expectDirectory: false);
    }

    /// <inheritdoc />
    public override SafeFileHandle CreateExclusive(OpenDirectory parent, string name)
    {
        int flags = WriteOnly | _platform.Create | _platform.Exclusive | _platform.NoFollow | _platform.CloseOnExec;
        int fd = _platform.IsMacOS && RuntimeInformation.ProcessArchitecture == Architecture.Arm64
            ? OpenAtVariadicApple(Descriptor(parent.Handle), name, flags, 0, 0, 0, 0, 0, NewFileMode)
            : OpenAtWithMode(Descriptor(parent.Handle), name, flags, NewFileMode);
        if (fd < 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), name);
        }

        return new SafeFileHandle(fd, ownsHandle: true);
    }

    /// <inheritdoc />
    public override void Rename(OpenDirectory fromParent, string from, OpenDirectory toParent, string to, bool replace)
    {
        int fromFd = Descriptor(fromParent.Handle);
        int toFd = Descriptor(toParent.Handle);
        int result = replace ? RenameAt(fromFd, from, toFd, to)
            : _platform.IsMacOS ? RenameAtExclusiveApple(fromFd, from, toFd, to, MacNoReplace)
            : RenameAt2(fromFd, from, toFd, to, LinuxNoReplace);
        if (result != 0)
        {
            int error = Marshal.GetLastPInvokeError();
            if (replace || _platform.IsMacOS || error != InvalidArgumentError)
            {
                throw Error(error, to);
            }

            // Some Linux file systems do not support RENAME_NOREPLACE. A hard link fails atomically if
            // the destination exists, and removing the source name then completes the rename.
            if (LinkAt(fromFd, from, toFd, to, 0) != 0)
            {
                throw Error(Marshal.GetLastPInvokeError(), to);
            }

            if (UnlinkAt(fromFd, from, 0) != 0)
            {
                throw Error(Marshal.GetLastPInvokeError(), from);
            }
        }
    }

    /// <inheritdoc />
    public override void DeleteFile(OpenDirectory parent, string name)
    {
        if (UnlinkAt(Descriptor(parent.Handle), name, 0) != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), name);
        }
    }

    /// <inheritdoc />
    public override void CreateDirectory(OpenDirectory parent, string name)
    {
        if (MkdirAt(Descriptor(parent.Handle), name, NewDirectoryMode) != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), name);
        }
    }

    /// <inheritdoc />
    public override void Flush(SafeFileHandle handle)
    {
        if (FSync(Descriptor(handle)) != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), ".");
        }
    }

    /// <inheritdoc />
    public override IReadOnlyList<NativeEntry> List(OpenDirectory directory)
    {
        // fdopendir takes ownership of the descriptor, therefore it receives a duplicate.
        int copy = Dup(Descriptor(directory.Handle));
        if (copy < 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), directory.Path);
        }

        nint stream = FdOpenDir(copy);
        if (stream == 0)
        {
            int error = Marshal.GetLastPInvokeError();
            Close(copy);
            throw Error(error, directory.Path);
        }

        var entries = new List<NativeEntry>();
        try
        {
            while (true)
            {
                nint entry = ReadDir(stream);
                if (entry == 0)
                {
                    int error = Marshal.GetLastPInvokeError();
                    if (error != 0)
                    {
                        throw Error(error, directory.Path);
                    }

                    break;
                }

                string name = Marshal.PtrToStringUTF8(entry + _platform.DirentNameOffset) ?? "";
                if (name is "." or "..")
                {
                    continue;
                }

                byte type = Marshal.ReadByte(entry, _platform.DirentTypeOffset);
                entries.Add(new NativeEntry(name, type == UnknownType ? Probe(directory, name) : KindOf(type)));
            }
        }
        finally
        {
            CloseDir(stream);
        }

        return entries;
    }

    /// <inheritdoc />
    public override unsafe FileKind KindOf(SafeFileHandle handle)
    {
        // struct statx has the same layout on every Linux architecture: 256 bytes, with the 16-bit
        // stx_mode at offset 28. struct stat of macOS arm64 is 144 bytes, with the 16-bit st_mode at
        // offset 4.
        byte* buffer = stackalloc byte[256];
        int result;
        int modeOffset;
        if (_platform.IsMacOS)
        {
            result = FStat(Descriptor(handle), buffer);
            modeOffset = 4;
        }
        else
        {
            result = StatX(Descriptor(handle), "", EmptyPathFlag, TypeMask, buffer);
            modeOffset = 28;
        }

        if (result != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), ".");
        }

        int mode = *(ushort*)(buffer + modeOffset) & TypeBits;
        return mode switch
        {
            RegularMode => FileKind.File,
            DirectoryMode => FileKind.Directory,
            LinkMode => FileKind.SymbolicLink,
            _ => FileKind.Other,
        };
    }

    private static FileKind KindOf(byte type) => type switch
    {
        RegularType => FileKind.File,
        DirectoryType => FileKind.Directory,
        LinkType => FileKind.SymbolicLink,
        _ => FileKind.Other,
    };

    /// <summary>
    /// Determines the type of an entry on a file system that does not report it in <c>d_type</c>.
    /// </summary>
    private FileKind Probe(OpenDirectory directory, string name)
    {
        try
        {
            using SafeFileHandle handle = OpenEntry(directory, name);
            return KindOf(handle);
        }
        catch (FileSystemException ex) when (ex.Code == FileSystemErrorCode.SymbolicLink)
        {
            return FileKind.SymbolicLink;
        }
        catch (FileSystemException)
        {
            return FileKind.Other;
        }
    }

    private SafeFileHandle Check(int fd, string name, bool expectDirectory)
    {
        if (fd < 0)
        {
            int error = Marshal.GetLastPInvokeError();
            throw error == NotDirectoryError && expectDirectory
                ? new FileSystemException(FileSystemErrorCode.NotADirectory, $"'{name}' is not a directory.")
                : Error(error, name);
        }

        return new SafeFileHandle(fd, ownsHandle: true);
    }

    private FileSystemException Error(int error, string name)
    {
        if (error == _platform.LoopError)
        {
            return new FileSystemException(FileSystemErrorCode.SymbolicLink, $"'{name}' is a symbolic link, which file operations do not follow.");
        }

        return error switch
        {
            NotFoundError => new FileSystemException(FileSystemErrorCode.NotFound, $"'{name}' does not exist."),
            AccessError => new FileSystemException(FileSystemErrorCode.AccessDenied, $"Access to '{name}' is denied."),
            NotDirectoryError => new FileSystemException(FileSystemErrorCode.NotADirectory, $"'{name}' is not a directory."),
            ExistsError => new FileSystemException(FileSystemErrorCode.AlreadyExists, $"'{name}' already exists."),
            IsDirectoryError => new FileSystemException(FileSystemErrorCode.NotAFile, $"'{name}' is a directory."),
            _ => new FileSystemException(FileSystemErrorCode.IOError, $"Cannot open '{name}': {Marshal.GetPInvokeErrorMessage(error)}"),
        };
    }

    private static int Descriptor(SafeFileHandle handle) => (int)handle.DangerousGetHandle();

    [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "realpath", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial nint RealPath(string path, nint resolved);

    [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int OpenAt(int directory, string path, int flags);

    /// <summary>
    /// Calls <c>openat</c> with the mode in the variadic position, for Linux, where variadic integer
    /// arguments are passed like named ones. The same holds for macOS on x64.
    /// </summary>
    [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int OpenAtWithMode(int directory, string path, int flags, int mode);

    /// <summary>
    /// Calls <c>openat</c> with the mode in the variadic position, for Apple arm64, where variadic
    /// arguments are passed on the stack. The five unused parameters fill the remaining argument
    /// registers, therefore <paramref name="mode"/> is passed on the stack, where <c>openat</c> reads it.
    /// </summary>
    [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int OpenAtVariadicApple(int directory, string path, int flags, nint unused1, nint unused2, nint unused3, nint unused4, nint unused5, int mode);

    [LibraryImport("libc", EntryPoint = "renameat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int RenameAt(int fromDirectory, string from, int toDirectory, string to);

    [LibraryImport("libc", EntryPoint = "renameat2", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int RenameAt2(int fromDirectory, string from, int toDirectory, string to, uint flags);

    [LibraryImport("libc", EntryPoint = "renameatx_np", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int RenameAtExclusiveApple(int fromDirectory, string from, int toDirectory, string to, uint flags);

    [LibraryImport("libc", EntryPoint = "linkat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int LinkAt(int fromDirectory, string from, int toDirectory, string to, int flags);

    [LibraryImport("libc", EntryPoint = "unlinkat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int UnlinkAt(int directory, string path, int flags);

    [LibraryImport("libc", EntryPoint = "mkdirat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int MkdirAt(int directory, string path, int mode);

    [LibraryImport("libc", EntryPoint = "fsync", SetLastError = true)]
    private static partial int FSync(int descriptor);

    [LibraryImport("libc", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static unsafe partial int StatX(int directory, string path, int flags, uint mask, byte* buffer);

    [LibraryImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static unsafe partial int FStat(int descriptor, byte* buffer);

    [LibraryImport("libc", EntryPoint = "dup", SetLastError = true)]
    private static partial int Dup(int descriptor);

    [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
    private static partial int Close(int descriptor);

    [LibraryImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
    private static partial nint FdOpenDir(int descriptor);

    [LibraryImport("libc", EntryPoint = "readdir", SetLastError = true)]
    private static partial nint ReadDir(nint stream);

    [LibraryImport("libc", EntryPoint = "closedir", SetLastError = true)]
    private static partial int CloseDir(nint stream);
}
