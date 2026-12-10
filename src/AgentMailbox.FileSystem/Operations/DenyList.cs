using AgentMailbox.FileSystem.Paths;
using AgentMailbox.Foundation.Text;

namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The paths that write operations reject, see <c>docs/Design.md</c> section 6.2, item 3, and <c>docs/FileTool.md</c> section 11.3.
/// </summary>
/// <remarks>
/// <para>
/// A default pattern matches at any depth of the absolute path, which consists of the components of
/// the resolved root directory followed by the relative path. A root inside <c>.git</c> therefore
/// rejects every write, and a root at <c>~/.config</c> rejects <c>fish/config.fish</c>. The patterns
/// of <c>deny_extra</c> match the relative path, with the rules of <see cref="Glob"/>.
/// </para>
/// <para>
/// Matching ignores case on every platform, because macOS, Windows and some Linux file systems
/// compare names without regard to case. Each character is folded to lowercase, and characters such
/// as U+017F LATIN SMALL LETTER LONG S and U+212A KELVIN SIGN are folded to the ASCII letters that
/// case-insensitive file systems may treat as equal.
/// </para>
/// </remarks>
public sealed class DenyList
{
    private readonly Glob[] _default;
    private readonly Glob[] _extra;
    private readonly string[] _rootComponents;

    internal DenyList(string resolvedRoot, IEnumerable<string> extra)
    {
        _rootComponents = resolvedRoot.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).Select(Fold).ToArray();
        _default = DefaultPatterns.Select(p => Glob.Parse(Fold(p.Contains('/') ? "**/" + p : p))).ToArray();
        _extra = extra.Select(p => Glob.Parse(Fold(p))).ToArray();
    }

    /// <summary>
    /// The default patterns. Files at these paths are run, sourced or obeyed by a program without a
    /// deliberate action of the user, therefore writing them amounts to remote command execution.
    /// Configuration can append patterns but cannot remove these.
    /// </summary>
    public static IReadOnlyList<string> DefaultPatterns { get; } =
    [
        ".git/**",
        ".ssh/**",
        ".bashrc",
        ".bash_profile",
        ".bash_login",
        ".bash_logout",
        ".profile",
        ".login",
        ".logout",
        ".zshrc",
        ".zshenv",
        ".zprofile",
        ".zlogin",
        ".zlogout",
        ".cshrc",
        ".tcshrc",
        ".config/fish/**",
        ".envrc",
        ".claude/**",
        ".codex/**",
        ".gemini/**",
        ".cursor/**",
        "CLAUDE.md",
        "CLAUDE.local.md",
        "AGENTS.md",
        "GEMINI.md",
        ".mcp.json",
        ".vscode/**",
        ".github/workflows/**",
    ];

    /// <summary>
    /// Returns the first pattern that <paramref name="path"/> matches, or <see langword="null"/> if the path may be written.
    /// </summary>
    public string? Match(RelativePath path)
    {
        string[] relative = path.Segments.Select(Fold).ToArray();
        string[] absolute = [.. _rootComponents, .. relative];
        for (int i = 0; i < _default.Length; i++)
        {
            if (_default[i].IsMatch(absolute))
            {
                return DefaultPatterns[i];
            }
        }

        return _extra.FirstOrDefault(glob => glob.IsMatch(relative))?.Pattern;
    }

    /// <summary>
    /// Throws if <paramref name="path"/> matches a pattern.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.Denied"/> if the path matches.</exception>
    public void Check(RelativePath path)
    {
        if (Match(path) is string pattern)
        {
            throw new FileSystemException(FileSystemErrorCode.Denied, $"'{path}' matches the deny list pattern '{pattern}'.");
        }
    }

    private static string Fold(string value)
    {
        return string.Create(value.Length, value, static (span, source) =>
        {
            for (int i = 0; i < source.Length; i++)
            {
                span[i] = Fold(source[i]);
            }
        });
    }

    /// <summary>
    /// Returns the lowercase form of <paramref name="c"/>. The invariant casing of .NET does not map
    /// letters outside ASCII to ASCII letters, therefore those mappings of the Unicode case folding
    /// are listed explicitly.
    /// </summary>
    private static char Fold(char c) => c switch
    {
        '\u017F' => 's',
        '\u0130' or '\u0131' => 'i',
        '\u212A' => 'k',
        '\u212B' => '\u00E5',
        _ => char.ToLowerInvariant(c),
    };
}
