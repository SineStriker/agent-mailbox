namespace AgentMailbox.FileSystem.Roots;

/// <summary>
/// The configuration of a named root, see <c>docs/Design.md</c> section 11.2.
/// </summary>
/// <param name="Name">The name of the root, used as the first component of a remote path.</param>
/// <param name="Path">The absolute path of the root directory. Symbolic links in it are resolved once at startup.</param>
/// <param name="Read">The machines allowed to read, or <c>*</c> for every machine.</param>
/// <param name="Write">The machines allowed to write, or <c>*</c> for every machine.</param>
/// <param name="DenyExtra">Glob patterns appended to the default deny list.</param>
public sealed record RootOptions(string Name, string Path, IReadOnlyList<string> Read, IReadOnlyList<string> Write, IReadOnlyList<string> DenyExtra)
{
    /// <summary>
    /// Whether machines with write access may delete regular files. The default is <see langword="false"/>.
    /// </summary>
    public bool AllowRemove { get; init; }
}
