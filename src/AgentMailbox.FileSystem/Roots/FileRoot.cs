using AgentMailbox.FileSystem.Native;
using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Paths;
using AgentMailbox.Foundation.IO;

namespace AgentMailbox.FileSystem.Roots;

/// <summary>
/// A named root whose directory has been resolved.
/// </summary>
public sealed class FileRoot
{
    /// <summary>
    /// The wildcard that grants access to every machine.
    /// </summary>
    public const string AnyMachine = "*";

    private readonly HashSet<string> _readers;
    private readonly HashSet<string> _writers;

    internal FileRoot(RootOptions options, string resolvedPath)
    {
        Name = options.Name;
        ResolvedPath = resolvedPath;
        _readers = new HashSet<string>(options.Read, StringComparer.Ordinal);
        _writers = new HashSet<string>(options.Write, StringComparer.Ordinal);
        DenyExtra = options.DenyExtra;
        AllowRemove = options.AllowRemove;
        DenyList = new DenyList(resolvedPath, options.DenyExtra);
    }

    /// <summary>
    /// The name of the root.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The absolute path of the root directory with symbolic links resolved.
    /// </summary>
    public string ResolvedPath { get; }

    /// <summary>
    /// Glob patterns appended to the default deny list.
    /// </summary>
    public IReadOnlyList<string> DenyExtra { get; }

    /// <summary>
    /// Whether machines with write access may delete regular files.
    /// </summary>
    public bool AllowRemove { get; }

    /// <summary>
    /// The paths of this root that write operations reject.
    /// </summary>
    public DenyList DenyList { get; }

    /// <summary>
    /// The lock that serializes the write operations of this process on this root.
    /// </summary>
    internal object WriteLock { get; } = new();

    /// <summary>
    /// Returns whether <paramref name="machine"/> has <paramref name="access"/> on this root.
    /// </summary>
    /// <remarks>
    /// Write access does not imply read access. Each permission lists its machines explicitly.
    /// </remarks>
    public bool Allows(string machine, RootAccess access)
    {
        HashSet<string> machines = access == RootAccess.Read ? _readers : _writers;
        return machines.Contains(AnyMachine) || machines.Contains(machine);
    }

    /// <summary>
    /// Opens the root directory for one operation.
    /// </summary>
    internal OpenDirectory Open(NativeFileAccess native) => native.OpenRoot(ResolvedPath);

    /// <summary>
    /// Opens the directory <paramref name="path"/> from the root, one component at a time without following symbolic links.
    /// </summary>
    internal OpenDirectory OpenDirectory(NativeFileAccess native, RelativePath path)
    {
        OpenDirectory directory = Open(native);
        foreach (string segment in path.Segments)
        {
            try
            {
                directory = native.Descend(directory, segment);
            }
            catch
            {
                directory.Dispose();
                throw;
            }
        }

        return directory;
    }
}
