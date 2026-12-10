using AgentMailbox.FileSystem.Native;

namespace AgentMailbox.FileSystem.Roots;

/// <summary>
/// The named roots of a machine and the access checks of <c>docs/Design.md</c> section 6.2, item 1.
/// </summary>
public sealed class RootSet
{
    private readonly Dictionary<string, FileRoot> _roots;

    private RootSet(Dictionary<string, FileRoot> roots)
    {
        _roots = roots;
    }

    /// <summary>
    /// An empty set, which rejects every file operation.
    /// </summary>
    public static RootSet Empty { get; } = new(new Dictionary<string, FileRoot>(StringComparer.Ordinal));

    /// <summary>
    /// The roots in the set.
    /// </summary>
    public IEnumerable<FileRoot> Roots => _roots.Values;

    /// <summary>
    /// Resolves the directory of every root and returns the set.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown if two roots have the same name.</exception>
    /// <exception cref="FileSystemException">Thrown if a root directory cannot be resolved, or file operations are not supported on this platform.</exception>
    public static RootSet Create(IEnumerable<RootOptions> options)
    {
        var roots = new Dictionary<string, FileRoot>(StringComparer.Ordinal);
        foreach (RootOptions option in options)
        {
            if (roots.ContainsKey(option.Name))
            {
                throw new ArgumentException($"The root '{option.Name}' is defined more than once.", nameof(options));
            }

            string resolved;
            try
            {
                resolved = NativeFileAccess.Current.Resolve(option.Path);
            }
            catch (FileSystemException ex) when (ex.Code != FileSystemErrorCode.Unsupported)
            {
                throw new FileSystemException(ex.Code, $"The directory of root '{option.Name}' cannot be resolved: {ex.Message}");
            }

            roots.Add(option.Name, new FileRoot(option, resolved));
        }

        return new RootSet(roots);
    }

    /// <summary>
    /// Returns the root <paramref name="name"/> if <paramref name="machine"/> has <paramref name="access"/> on it.
    /// </summary>
    /// <remarks>
    /// A root without access is reported in the same way as a missing root, therefore the requesting
    /// machine cannot learn the names of roots that it cannot use.
    /// </remarks>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.UnknownRoot"/> if the root does not exist or the access is not granted.</exception>
    public FileRoot Get(string name, string machine, RootAccess access)
    {
        if (_roots.TryGetValue(name, out FileRoot? root) && root.Allows(machine, access))
        {
            return root;
        }

        throw new FileSystemException(FileSystemErrorCode.UnknownRoot, $"No root named '{name}' is available to this machine.");
    }
}
