using System.Text;

namespace AgentMailbox.FileSystem.Paths;

/// <summary>
/// A validated path relative to a root, with components separated by <c>/</c>.
/// </summary>
/// <remarks>
/// <para>
/// The empty path and <c>.</c> denote the root itself. A trailing <c>/</c> is accepted and ignored.
/// The following paths are rejected on every platform: absolute paths, paths containing <c>\</c>,
/// NUL or another control character, empty components, the components <c>.</c> and <c>..</c>, a
/// component longer than <see cref="MaxComponentBytes"/> bytes and a path longer than
/// <see cref="MaxPathBytes"/> bytes in UTF-8.
/// </para>
/// <para>
/// With Windows rules a component is also rejected if it contains <c>: * ? " &lt; &gt; |</c>, ends
/// with a dot or a space, or contains <c>~</c> followed by a digit. The colon introduces an alternate
/// data stream. Trailing dots and spaces are removed by Win32 path normalization. A component such
/// as <c>GIT~1</c> may be an 8.3 short name, an alias of another entry that would evade the deny list.
/// </para>
/// </remarks>
public sealed class RelativePath : IEquatable<RelativePath>
{
    /// <summary>
    /// The maximum length of a component in UTF-8 bytes.
    /// </summary>
    public const int MaxComponentBytes = 255;

    /// <summary>
    /// The maximum length of a path in UTF-8 bytes.
    /// </summary>
    public const int MaxPathBytes = 4096;

    private RelativePath(IReadOnlyList<string> segments)
    {
        Segments = segments;
    }

    /// <summary>
    /// The path of the root itself.
    /// </summary>
    public static RelativePath Root { get; } = new([]);

    /// <summary>
    /// The components of the path. The list is empty for the root.
    /// </summary>
    public IReadOnlyList<string> Segments { get; }

    /// <summary>
    /// Returns whether the path denotes the root.
    /// </summary>
    public bool IsRoot => Segments.Count == 0;

    /// <summary>
    /// Returns the last component, or the empty string for the root.
    /// </summary>
    public string Name => IsRoot ? "" : Segments[^1];

    /// <summary>
    /// Returns the path of the parent directory, or the root for the root itself.
    /// </summary>
    public RelativePath Parent => IsRoot ? this : new RelativePath(Segments.Take(Segments.Count - 1).ToArray());

    /// <summary>
    /// Parses <paramref name="value"/> with the rules of the current platform.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.InvalidPath"/> if the path is rejected.</exception>
    public static RelativePath Parse(string value) => Parse(value, OperatingSystem.IsWindows());

    /// <summary>
    /// Parses <paramref name="value"/>, applying the Windows rules if <paramref name="windows"/> is <see langword="true"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.InvalidPath"/> if the path is rejected.</exception>
    internal static RelativePath Parse(string value, bool windows)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value is "" or "." or "./")
        {
            return Root;
        }

        if (Encoding.UTF8.GetByteCount(value) > MaxPathBytes)
        {
            throw Invalid($"The path is longer than {MaxPathBytes} bytes.");
        }

        if (value[0] == '/')
        {
            throw Invalid("The path must be relative to the root.");
        }

        string trimmed = value.EndsWith('/') ? value[..^1] : value;
        string[] segments = trimmed.Split('/');
        foreach (string segment in segments)
        {
            CheckSegment(segment, windows);
        }

        return new RelativePath(segments);
    }

    /// <summary>
    /// Returns the path of the entry <paramref name="name"/> inside this directory.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.InvalidPath"/> if <paramref name="name"/> is not a valid component.</exception>
    public RelativePath Append(string name)
    {
        CheckSegment(name, OperatingSystem.IsWindows());
        return new RelativePath([.. Segments, name]);
    }

    /// <summary>
    /// Returns whether <paramref name="name"/> is a valid component with the rules of the current platform.
    /// </summary>
    public static bool IsValidName(string name)
    {
        try
        {
            CheckSegment(name, OperatingSystem.IsWindows());
            return true;
        }
        catch (FileSystemException)
        {
            return false;
        }
    }

    /// <summary>
    /// Returns the path with components separated by <c>/</c>, or <c>.</c> for the root.
    /// </summary>
    public override string ToString() => IsRoot ? "." : string.Join('/', Segments);

    /// <inheritdoc />
    public bool Equals(RelativePath? other) => other is not null && Segments.SequenceEqual(other.Segments, StringComparer.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as RelativePath);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(ToString());

    private static void CheckSegment(string segment, bool windows)
    {
        if (segment.Length == 0)
        {
            throw Invalid("The path contains an empty component.");
        }

        if (segment is "." or "..")
        {
            throw Invalid($"The path contains the component '{segment}'.");
        }

        if (Encoding.UTF8.GetByteCount(segment) > MaxComponentBytes)
        {
            throw Invalid($"A component of the path is longer than {MaxComponentBytes} bytes.");
        }

        for (int i = 0; i < segment.Length; i++)
        {
            char c = segment[i];
            if (c == '/')
            {
                throw Invalid("A component must not contain '/'.");
            }

            if (char.IsControl(c) || c == '\\')
            {
                throw Invalid("The path contains a backslash or a control character.");
            }

            if (windows && c is ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                throw Invalid($"The path contains the character '{c}', which is not accepted on Windows.");
            }

            if (windows && c == '~' && i + 1 < segment.Length && char.IsAsciiDigit(segment[i + 1]))
            {
                throw Invalid($"The component '{segment}' may be a Windows short name, which is not accepted.");
            }
        }

        if (windows && segment[^1] is '.' or ' ')
        {
            throw Invalid($"The component '{segment}' ends with a dot or a space, which is not accepted on Windows.");
        }
    }

    private static FileSystemException Invalid(string message) => new(FileSystemErrorCode.InvalidPath, message);
}
