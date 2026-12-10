using Microsoft.Win32.SafeHandles;

namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// An open directory handle reached from a root without following symbolic links.
/// </summary>
/// <remarks>
/// On Windows the handles of all ancestors up to the root stay open in <see cref="Ancestors"/>. They
/// are opened without delete sharing, which prevents renaming or replacing any directory on the path
/// while the operation runs.
/// </remarks>
internal sealed class OpenDirectory : IDisposable
{
    private bool _transferred;

    /// <summary>
    /// Initializes a directory handle.
    /// </summary>
    /// <param name="handle">The handle of the directory.</param>
    /// <param name="path">The absolute path used to open the directory. On Unix it serves diagnostics only.</param>
    /// <param name="ancestors">The handles that must stay open as long as this one, or <see langword="null"/>.</param>
    public OpenDirectory(SafeFileHandle handle, string path, IReadOnlyList<SafeFileHandle>? ancestors = null)
    {
        Handle = handle;
        Path = path;
        Ancestors = ancestors ?? [];
    }

    /// <summary>
    /// The handle of the directory.
    /// </summary>
    public SafeFileHandle Handle { get; }

    /// <summary>
    /// The absolute path used to open the directory.
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// The ancestor handles kept open on Windows.
    /// </summary>
    public IReadOnlyList<SafeFileHandle> Ancestors { get; }

    /// <summary>
    /// Records that the handles now belong to a child directory, therefore <see cref="Dispose"/> leaves them open.
    /// </summary>
    public void Transfer() => _transferred = true;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_transferred)
        {
            return;
        }

        Handle.Dispose();
        foreach (SafeFileHandle ancestor in Ancestors)
        {
            ancestor.Dispose();
        }
    }
}
