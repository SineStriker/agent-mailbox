namespace AgentMailbox.Foundation.Text;

/// <summary>
/// A glob pattern matched against relative paths, given as their components.
/// </summary>
/// <remarks>
/// <para>
/// A pattern without <c>/</c>, such as <c>*.py</c>, matches the last component of a path at any
/// depth. A pattern with <c>/</c>, such as <c>src/*.py</c>, matches the whole path from the root. A
/// trailing <c>/</c> is ignored.
/// </para>
/// <para>
/// Inside a component, <c>*</c> matches any sequence of characters, <c>?</c> matches one character,
/// and <c>[abc]</c>, <c>[a-z]</c> and <c>[!a]</c> match one character of a set. The component
/// <c>**</c> matches zero or more components. Matching takes time proportional to the product of the
/// pattern length and the path length, without exponential backtracking.
/// </para>
/// </remarks>
public sealed class Glob
{
    private const string AnyComponents = "**";

    private readonly string[] _segments;
    private readonly bool _nameOnly;
    private readonly StringComparison _comparison;

    private Glob(string pattern, string[] segments, bool nameOnly, bool ignoreCase)
    {
        Pattern = pattern;
        _segments = segments;
        _nameOnly = nameOnly;
        _comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    }

    /// <summary>
    /// The pattern as given.
    /// </summary>
    public string Pattern { get; }

    /// <summary>
    /// Parses <paramref name="pattern"/>.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="ignoreCase">Whether letters match regardless of case.</param>
    /// <exception cref="ArgumentException">Thrown if the pattern is empty, absolute, or contains an empty component or an unterminated character set.</exception>
    public static Glob Parse(string pattern, bool ignoreCase = false)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        string trimmed = pattern.EndsWith('/') ? pattern[..^1] : pattern;
        if (trimmed.Length == 0 || trimmed[0] == '/')
        {
            throw new ArgumentException($"The glob '{pattern}' must be a non-empty relative pattern.", nameof(pattern));
        }

        string[] segments = trimmed.Split('/');
        foreach (string segment in segments)
        {
            if (segment.Length == 0)
            {
                throw new ArgumentException($"The glob '{pattern}' contains an empty component.", nameof(pattern));
            }

            CheckSets(segment, pattern);
        }

        return new Glob(pattern, segments, nameOnly: segments.Length == 1, ignoreCase);
    }

    /// <summary>
    /// Returns whether the relative path <paramref name="path"/>, with components separated by <c>/</c>, matches the pattern.
    /// </summary>
    public bool IsMatch(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return IsMatch(path.Length == 0 ? [] : path.Split('/'));
    }

    /// <summary>
    /// Returns whether the path made of <paramref name="components"/> matches the pattern. An empty list never matches.
    /// </summary>
    public bool IsMatch(IReadOnlyList<string> components)
    {
        if (components.Count == 0)
        {
            return false;
        }

        if (_nameOnly)
        {
            return _segments[0] == AnyComponents || MatchSegment(_segments[0], components[^1]);
        }

        return MatchPath(components);
    }

    /// <summary>
    /// Matches path components against pattern components, where <c>**</c> matches zero or more components.
    /// </summary>
    private bool MatchPath(IReadOnlyList<string> components)
    {
        // reachable[j] records whether the first i pattern segments can match the first j components.
        int count = components.Count;
        var reachable = new bool[count + 1];
        reachable[0] = true;
        foreach (string segment in _segments)
        {
            var next = new bool[count + 1];
            if (segment == AnyComponents)
            {
                bool any = false;
                for (int j = 0; j <= count; j++)
                {
                    any |= reachable[j];
                    next[j] = any;
                }
            }
            else
            {
                for (int j = 0; j < count; j++)
                {
                    next[j + 1] = reachable[j] && MatchSegment(segment, components[j]);
                }
            }

            reachable = next;
        }

        return reachable[count];
    }

    /// <summary>
    /// Matches one component with <c>*</c>, <c>?</c> and character sets, backtracking only to the last <c>*</c>.
    /// </summary>
    private bool MatchSegment(string pattern, string text)
    {
        int p = 0;
        int t = 0;
        int starPattern = -1;
        int starText = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '*')
            {
                starPattern = p++;
                starText = t;
                continue;
            }

            if (p < pattern.Length && MatchChar(pattern, ref p, text[t]))
            {
                t++;
                continue;
            }

            if (starPattern < 0)
            {
                return false;
            }

            p = starPattern + 1;
            t = ++starText;
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    /// <summary>
    /// Matches one pattern element at <paramref name="p"/> against <paramref name="c"/>, advancing <paramref name="p"/> past the element on success.
    /// </summary>
    private bool MatchChar(string pattern, ref int p, char c)
    {
        char head = pattern[p];
        if (head == '?')
        {
            p++;
            return true;
        }

        if (head != '[')
        {
            bool equal = _comparison == StringComparison.Ordinal
                ? head == c
                : char.ToLowerInvariant(head) == char.ToLowerInvariant(c);
            if (equal)
            {
                p++;
                return true;
            }

            return false;
        }

        int i = p + 1;
        bool negate = i < pattern.Length && pattern[i] == '!';
        if (negate)
        {
            i++;
        }

        bool found = false;
        bool first = true;
        while (pattern[i] != ']' || first)
        {
            char low = pattern[i];
            char high = low;
            if (i + 2 < pattern.Length && pattern[i + 1] == '-' && pattern[i + 2] != ']')
            {
                high = pattern[i + 2];
                i += 2;
            }

            found |= InRange(c, low, high);
            first = false;
            i++;
        }

        if (found == negate)
        {
            return false;
        }

        p = i + 1;
        return true;
    }

    private bool InRange(char c, char low, char high)
    {
        if (c >= low && c <= high)
        {
            return true;
        }

        if (_comparison != StringComparison.OrdinalIgnoreCase)
        {
            return false;
        }

        char lower = char.ToLowerInvariant(c);
        char upper = char.ToUpperInvariant(c);
        return (lower >= low && lower <= high) || (upper >= low && upper <= high);
    }

    private static void CheckSets(string segment, string pattern)
    {
        for (int i = 0; i < segment.Length; i++)
        {
            if (segment[i] != '[')
            {
                continue;
            }

            int j = i + 1;
            if (j < segment.Length && segment[j] == '!')
            {
                j++;
            }

            // The first character of a set may be ']', therefore the search for the end starts after it.
            j++;
            while (j < segment.Length && segment[j] != ']')
            {
                j++;
            }

            if (j >= segment.Length)
            {
                throw new ArgumentException($"The glob '{pattern}' contains an unterminated character set.", nameof(pattern));
            }

            i = j;
        }
    }

    /// <inheritdoc />
    public override string ToString() => Pattern;
}
