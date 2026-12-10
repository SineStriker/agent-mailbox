using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.Foundation.IO;

/// <summary>
/// Opens files and directories below a root directory without following symbolic links. The
/// file tool of agent-mailbox relies on this class for the path checks of <c>docs/Design.md</c> section 6.2.
/// </summary>
/// <remarks>
/// <para>
/// Every path below a root is opened one component at a time, relative to the handle of the parent
/// directory. No component is resolved by name from the root again, therefore replacing a directory
/// with a symbolic link while an operation runs cannot redirect the operation outside the root.
/// </para>
/// <para>
/// A symbolic link or another reparse point at any level below the root is rejected, also if it
/// points inside the root. Links in the configured path of the root itself are resolved when the
/// root is opened.
/// </para>
/// </remarks>
public abstract class NativeFiles
{
    private static readonly Lazy<NativeFiles?> CurrentInstance = new(Create);

    /// <summary>
    /// Returns the implementation for the current platform.
    /// </summary>
    /// <exception cref="FileAccessException">Thrown if the platform is not supported.</exception>
    public static NativeFiles Current => CurrentInstance.Value ?? throw new FileAccessException(FileAccessError.Unsupported,
        $"File operations are not supported on {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}).");

    /// <summary>
    /// Returns the absolute path of the directory <paramref name="path"/> with all symbolic links resolved.
    /// </summary>
    /// <remarks>
    /// A caller resolves the path of each root once, for example at startup. Later operations open the resolved
    /// path with <see cref="OpenRoot"/>, which does not follow links.
    /// </remarks>
    public abstract string Resolve(string path);

    /// <summary>
    /// Opens the directory at the resolved absolute path <paramref name="resolved"/>, starting from the
    /// root of its volume and not following symbolic links at any level.
    /// </summary>
    /// <exception cref="FileAccessException">Thrown with <see cref="FileAccessError.Unavailable"/> if the directory cannot be reached.</exception>
    public OpenDirectory OpenRoot(string resolved)
    {
        string volume = Path.GetPathRoot(resolved) ?? throw Unavailable();
        string[] components = resolved[volume.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        OpenDirectory directory;
        try
        {
            directory = OpenVolume(volume);
        }
        catch (FileAccessException)
        {
            throw Unavailable();
        }

        foreach (string component in components)
        {
            try
            {
                directory = Descend(directory, component);
            }
            catch (FileAccessException)
            {
                directory.Dispose();
                throw Unavailable();
            }
        }

        return directory;
    }

    /// <summary>
    /// Opens the root directory of the volume <paramref name="volume"/>, such as <c>/</c> or <c>\\?\C:\</c>.
    /// </summary>
    protected abstract OpenDirectory OpenVolume(string volume);

    /// <summary>
    /// Opens the subdirectory <paramref name="name"/> of <paramref name="parent"/> without following a symbolic link.
    /// </summary>
    /// <remarks>
    /// On success the returned directory owns <paramref name="parent"/>, and disposing
    /// <paramref name="parent"/> has no effect. On failure the caller still owns <paramref name="parent"/>.
    /// </remarks>
    public abstract OpenDirectory Descend(OpenDirectory parent, string name);

    /// <summary>
    /// Opens the entry <paramref name="name"/> of <paramref name="parent"/> for reading without following a symbolic link.
    /// </summary>
    /// <remarks>
    /// The entry may be a directory. The caller checks the type of the opened handle. Opening does not
    /// block on a named pipe.
    /// </remarks>
    public abstract SafeFileHandle OpenEntry(OpenDirectory parent, string name);

    /// <summary>
    /// Creates the regular file <paramref name="name"/> in <paramref name="parent"/> and opens it for writing.
    /// </summary>
    /// <remarks>
    /// The creation fails if any entry with the name exists, including a symbolic link. The new file
    /// has the permissions <c>0666</c> reduced by the umask, therefore it is never executable.
    /// </remarks>
    /// <exception cref="FileAccessException">Thrown with <see cref="FileAccessError.AlreadyExists"/> if the name exists.</exception>
    public abstract SafeFileHandle CreateExclusive(OpenDirectory parent, string name);

    /// <summary>
    /// Renames <paramref name="from"/> in <paramref name="fromParent"/> to <paramref name="to"/> in <paramref name="toParent"/>.
    /// </summary>
    /// <param name="fromParent">The directory of the source entry.</param>
    /// <param name="from">The name of the source entry.</param>
    /// <param name="toParent">The directory of the destination entry.</param>
    /// <param name="to">The name of the destination entry.</param>
    /// <param name="replace">Whether an existing destination is replaced. If <see langword="false"/>, the check and the rename are one atomic step.</param>
    /// <exception cref="FileAccessException">Thrown with <see cref="FileAccessError.AlreadyExists"/> if <paramref name="replace"/> is <see langword="false"/> and the destination exists.</exception>
    public abstract void Rename(OpenDirectory fromParent, string from, OpenDirectory toParent, string to, bool replace);

    /// <summary>
    /// Removes the entry <paramref name="name"/> of <paramref name="parent"/>, which must not be a directory.
    /// </summary>
    public abstract void DeleteFile(OpenDirectory parent, string name);

    /// <summary>
    /// Creates the directory <paramref name="name"/> in <paramref name="parent"/> with the permissions <c>0777</c> reduced by the umask.
    /// </summary>
    /// <exception cref="FileAccessException">Thrown with <see cref="FileAccessError.AlreadyExists"/> if the name exists.</exception>
    public abstract void CreateDirectory(OpenDirectory parent, string name);

    /// <summary>
    /// Writes the buffered data of a file or directory to the storage device.
    /// </summary>
    public abstract void Flush(SafeFileHandle handle);

    /// <summary>
    /// Returns the type of the file or directory open as <paramref name="handle"/>.
    /// </summary>
    public abstract EntryKind KindOf(SafeFileHandle handle);

    /// <summary>
    /// Returns the entries of <paramref name="directory"/> except <c>.</c> and <c>..</c>, without following symbolic links.
    /// </summary>
    public abstract IReadOnlyList<DirectoryChild> List(OpenDirectory directory);

    private static FileAccessException Unavailable() => new(FileAccessError.Unavailable,
        "The root directory does not exist, is not accessible, or has been replaced by a symbolic link since its path was resolved.");

    private static NativeFiles? Create()
    {
        if (OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture is Architecture.X64 or Architecture.Arm64)
        {
            return new UnixNativeFiles(UnixPlatform.ForLinux(RuntimeInformation.OSArchitecture));
        }

        // Intel Macs require the $INODE64 variants of the directory functions and are not supported.
        if (OperatingSystem.IsMacOS() && RuntimeInformation.OSArchitecture == Architecture.Arm64)
        {
            return new UnixNativeFiles(UnixPlatform.MacOS);
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsNativeFiles();
        }

        return null;
    }
}
