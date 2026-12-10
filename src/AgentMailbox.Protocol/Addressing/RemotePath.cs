namespace AgentMailbox.Protocol.Addressing;

/// <summary>
/// A path on a named root of a machine, written as <c>machine:root/path</c>, see <c>docs/Design.md</c> section 6.1.
/// </summary>
/// <remarks>
/// An empty machine, as in <c>:root/path</c>, denotes the machine of the local daemon. The path after
/// the root may be empty, which denotes the root itself. The path is validated by the target machine.
/// </remarks>
/// <param name="Machine">The machine identifier, or the empty string for the local machine.</param>
/// <param name="Root">The name of the root.</param>
/// <param name="Path">The path relative to the root, or <c>.</c> for the root itself.</param>
public sealed record RemotePath(string Machine, string Root, string Path)
{
    /// <summary>
    /// Returns whether the path names the machine of the local daemon without its identifier.
    /// </summary>
    public bool IsLocal => Machine.Length == 0;

    /// <summary>
    /// Parses <paramref name="text"/>, or returns <see langword="null"/> if it is not of the form <c>[machine]:root[/path]</c>.
    /// </summary>
    public static RemotePath? TryParse(string text)
    {
        int colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return null;
        }

        string machine = text[..colon];
        string rest = text[(colon + 1)..];
        int slash = rest.IndexOf('/', StringComparison.Ordinal);
        string root = slash < 0 ? rest : rest[..slash];
        string path = slash < 0 ? "" : rest[(slash + 1)..];
        if ((machine.Length > 0 && !Identifier.IsValid(machine)) || !Identifier.IsValid(root))
        {
            return null;
        }

        return new RemotePath(machine, root, path.Length == 0 ? "." : path);
    }

    /// <summary>
    /// Returns the path with <paramref name="machine"/> in place of an empty machine.
    /// </summary>
    public RemotePath WithMachine(string machine) => IsLocal ? this with { Machine = machine } : this;

    /// <summary>
    /// Returns the text form <c>machine:root/path</c>.
    /// </summary>
    public override string ToString() => Path == "." ? $"{Machine}:{Root}" : $"{Machine}:{Root}/{Path}";
}
