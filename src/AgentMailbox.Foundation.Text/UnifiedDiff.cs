using System.Globalization;
using System.Text;

namespace AgentMailbox.Foundation.Text;

/// <summary>
/// Computes line differences with the algorithm of Myers and formats them as a unified diff.
/// </summary>
/// <remarks>
/// <para>
/// Lines are compared together with their terminator, therefore a missing newline at the end of a
/// file is a difference. The output marks such a line with <c>\ No newline at end of file</c>, as GNU
/// diff does.
/// </para>
/// <para>
/// The common prefix and suffix are removed before the search. If the remaining edit distance exceeds
/// <see cref="MaxDistance"/>, the remaining lines are reported as replaced, which bounds the memory
/// of the search to the square of <see cref="MaxDistance"/>.
/// </para>
/// </remarks>
public static class UnifiedDiff
{
    /// <summary>
    /// The largest edit distance that the search explores before it reports a replacement.
    /// </summary>
    internal const int MaxDistance = 2_000;

    private const string NoNewline = "\\ No newline at end of file";

    /// <summary>
    /// Returns the unified diff of <paramref name="oldText"/> and <paramref name="newText"/>, or the empty string if they are equal.
    /// </summary>
    public static string Format(string oldText, string newText, string oldLabel, string newLabel, int context = 3)
    {
        string[] a = SplitLines(oldText);
        string[] b = SplitLines(newText);
        List<Edit> edits = Compute(a, b);
        if (edits.All(e => e.Kind == EditKind.Equal))
        {
            return "";
        }

        var output = new StringBuilder();
        output.Append("--- ").Append(oldLabel).Append('\n');
        output.Append("+++ ").Append(newLabel).Append('\n');
        foreach ((int start, int end) in Hunks(edits, context))
        {
            WriteHunk(output, a, b, edits, start, end);
        }

        return output.ToString();
    }

    /// <summary>
    /// Splits <paramref name="text"/> into lines that keep their <c>\n</c> terminator.
    /// </summary>
    internal static string[] SplitLines(string text)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0)
            {
                lines.Add(text[start..]);
                break;
            }

            lines.Add(text[start..(end + 1)]);
            start = end + 1;
        }

        return [.. lines];
    }

    /// <summary>
    /// Returns an edit script that transforms <paramref name="a"/> into <paramref name="b"/>, in order of the lines.
    /// </summary>
    internal static List<Edit> Compute(string[] a, string[] b)
    {
        int prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
        {
            prefix++;
        }

        int suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[^(suffix + 1)] == b[^(suffix + 1)])
        {
            suffix++;
        }

        var edits = new List<Edit>();
        for (int i = 0; i < prefix; i++)
        {
            edits.Add(new Edit(EditKind.Equal, i, i));
        }

        edits.AddRange(Middle(a, b, prefix, a.Length - suffix, b.Length - suffix));
        for (int i = suffix; i > 0; i--)
        {
            edits.Add(new Edit(EditKind.Equal, a.Length - i, b.Length - i));
        }

        return edits;
    }

    /// <summary>
    /// Runs the greedy search of Myers on <c>a[start..aEnd]</c> and <c>b[start..bEnd]</c>.
    /// </summary>
    private static List<Edit> Middle(string[] a, string[] b, int start, int aEnd, int bEnd)
    {
        int n = aEnd - start;
        int m = bEnd - start;
        int max = Math.Min(n + m, MaxDistance);
        var trace = new List<int[]>();
        var v = new int[2 * max + 3];
        int offset = max + 1;
        for (int d = 0; d <= max; d++)
        {
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1])
                    ? v[offset + k + 1]
                    : v[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[start + x] == b[start + y])
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;
                if (x >= n && y >= m)
                {
                    trace.Add((int[])v.Clone());
                    return Backtrack(trace, offset, start, n, m);
                }
            }

            trace.Add((int[])v.Clone());
        }

        // The distance exceeds the limit. The remaining lines are reported as replaced.
        var replaced = new List<Edit>();
        for (int i = 0; i < n; i++)
        {
            replaced.Add(new Edit(EditKind.Delete, start + i, -1));
        }

        for (int j = 0; j < m; j++)
        {
            replaced.Add(new Edit(EditKind.Insert, -1, start + j));
        }

        return replaced;
    }

    private static List<Edit> Backtrack(List<int[]> trace, int offset, int start, int n, int m)
    {
        var edits = new List<Edit>();
        int x = n;
        int y = m;
        for (int d = trace.Count - 1; d >= 0; d--)
        {
            int k = x - y;
            int previousK;
            if (d == 0)
            {
                previousK = 0;
            }
            else
            {
                int[] previous = trace[d - 1];
                previousK = k == -d || (k != d && previous[offset + k - 1] < previous[offset + k + 1]) ? k + 1 : k - 1;
            }

            int previousX = d == 0 ? 0 : trace[d - 1][offset + previousK];
            int previousY = previousX - previousK;
            while (x > previousX && y > previousY)
            {
                x--;
                y--;
                edits.Add(new Edit(EditKind.Equal, start + x, start + y));
            }

            if (d > 0)
            {
                if (x == previousX)
                {
                    edits.Add(new Edit(EditKind.Insert, -1, start + previousY));
                }
                else
                {
                    edits.Add(new Edit(EditKind.Delete, start + previousX, -1));
                }
            }

            x = previousX;
            y = previousY;
        }

        edits.Reverse();
        return edits;
    }

    /// <summary>
    /// Returns the ranges of the edit script that form hunks with <paramref name="context"/> equal lines around each change.
    /// </summary>
    private static List<(int Start, int End)> Hunks(List<Edit> edits, int context)
    {
        var hunks = new List<(int Start, int End)>();
        int i = 0;
        while (i < edits.Count)
        {
            if (edits[i].Kind == EditKind.Equal)
            {
                i++;
                continue;
            }

            int start = Math.Max(0, i - context);
            int end = i;
            while (end < edits.Count)
            {
                if (edits[end].Kind != EditKind.Equal)
                {
                    end++;
                    continue;
                }

                int run = end;
                while (run < edits.Count && edits[run].Kind == EditKind.Equal)
                {
                    run++;
                }

                // Two changes separated by at most twice the context share one hunk.
                if (run < edits.Count && run - end <= 2 * context)
                {
                    end = run;
                    continue;
                }

                end = Math.Min(run, end + context);
                break;
            }

            if (hunks.Count > 0 && start <= hunks[^1].End)
            {
                hunks[^1] = (hunks[^1].Start, end);
            }
            else
            {
                hunks.Add((start, end));
            }

            i = end;
        }

        return hunks;
    }

    private static void WriteHunk(StringBuilder output, string[] a, string[] b, List<Edit> edits, int start, int end)
    {
        int aStart = -1;
        int bStart = -1;
        int aCount = 0;
        int bCount = 0;
        for (int i = start; i < end; i++)
        {
            Edit edit = edits[i];
            if (edit.OldIndex >= 0)
            {
                aStart = aStart < 0 ? edit.OldIndex : aStart;
                aCount++;
            }

            if (edit.NewIndex >= 0)
            {
                bStart = bStart < 0 ? edit.NewIndex : bStart;
                bCount++;
            }
        }

        // A range without lines starts at the number of lines before it, as in GNU diff.
        aStart = aCount == 0 ? LinesBefore(edits, start, old: true) : aStart + 1;
        bStart = bCount == 0 ? LinesBefore(edits, start, old: false) : bStart + 1;
        output.Append(CultureInfo.InvariantCulture, $"@@ -{aStart},{aCount} +{bStart},{bCount} @@\n");
        for (int i = start; i < end; i++)
        {
            Edit edit = edits[i];
            (char sign, string line) = edit.Kind switch
            {
                EditKind.Equal => (' ', a[edit.OldIndex]),
                EditKind.Delete => ('-', a[edit.OldIndex]),
                _ => ('+', b[edit.NewIndex]),
            };
            output.Append(sign).Append(line);
            if (!line.EndsWith('\n'))
            {
                output.Append('\n').Append(NoNewline).Append('\n');
            }
        }
    }

    private static int LinesBefore(List<Edit> edits, int index, bool old)
    {
        int count = 0;
        for (int i = 0; i < index; i++)
        {
            if ((old ? edits[i].OldIndex : edits[i].NewIndex) >= 0)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Specifies the kind of an edit.
    /// </summary>
    internal enum EditKind
    {
        /// <summary>
        /// The line is present in both files.
        /// </summary>
        Equal,

        /// <summary>
        /// The line is present only in the old file.
        /// </summary>
        Delete,

        /// <summary>
        /// The line is present only in the new file.
        /// </summary>
        Insert,
    }

    /// <summary>
    /// One step of an edit script.
    /// </summary>
    /// <param name="Kind">The kind of the edit.</param>
    /// <param name="OldIndex">The zero-based line in the old file, or -1 for an insertion.</param>
    /// <param name="NewIndex">The zero-based line in the new file, or -1 for a deletion.</param>
    internal sealed record Edit(EditKind Kind, int OldIndex, int NewIndex);
}
