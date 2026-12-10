using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// Opens files and directories below a root without following symbolic links, as required by
/// <c>docs/Design.md</c> section 6.2.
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
internal abstract class NativeFiles
{
    private static readonly Lazy<NativeFiles?> CurrentInstance = new(Create);

    /// <summary>
    /// Returns the implementation for the current platform.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown if the platform is not supported.</exception>
    public static NativeFiles Current => CurrentInstance.Value ?? throw new FileSystemException(FileSystemErrorCode.Unsupported,
        $"File operations are not supported on {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture}).");

    /// <summary>
    /// Returns the absolute path of the directory <paramref name="path"/> with all symbolic links resolved.
    /// </summary>
    /// <remarks>
    /// The daemon resolves the path of each root once at startup. Later operations open the resolved
    /// path with <see cref="OpenRoot"/>, which does not follow links.
    /// </remarks>
    public abstract string Resolve(string path);

    /// <summary>
    /// Opens the directory at the resolved absolute path <paramref name="resolved"/>, starting from the
    /// root of its volume and not following symbolic links at any level.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.RootUnavailable"/> if the directory cannot be reached.</exception>
    public OpenDirectory OpenRoot(string resolved)
    {
        string volume = Path.GetPathRoot(resolved) ?? throw Unavailable();
        string[] components = resolved[volume.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        OpenDirectory directory;
        try
        {
            directory = OpenVolume(volume);
        }
        catch (FileSystemException)
        {
            throw Unavailable();
        }

        foreach (string component in components)
        {
            try
            {
                directory = Descend(directory, component);
            }
            catch (FileSystemException)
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
    /// Returns the type of the file or directory open as <paramref name="handle"/>.
    /// </summary>
    public abstract FileKind KindOf(SafeFileHandle handle);

    /// <summary>
    /// Returns the entries of <paramref name="directory"/> except <c>.</c> and <c>..</c>, without following symbolic links.
    /// </summary>
    public abstract IReadOnlyList<NativeEntry> List(OpenDirectory directory);

    private static FileSystemException Unavailable() => new(FileSystemErrorCode.RootUnavailable,
        "The root directory does not exist, is not accessible, or has been replaced by a symbolic link since the daemon started.");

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
