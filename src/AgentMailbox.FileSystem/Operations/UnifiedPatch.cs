using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// Applies a unified diff of one file exactly, without fuzz and without offsets.
/// </summary>
/// <remarks>
/// <para>
/// The patch may start with <c>diff</c>, <c>index</c>, <c>---</c> and <c>+++</c> lines, whose file
/// names are ignored. Each hunk must start at the line given in its header, every context and removed
/// line must equal the file content, and the line counts must equal the header. A patch for more than
/// one file is rejected. Empty lines between hunks are ignored, and an empty line inside a hunk is an
/// empty context line.
/// </para>
/// <para>
/// A line ends at <c>\n</c>. A <c>\r</c> before it belongs to the line text and must appear in the
/// patch. The marker <c>\ No newline at end of file</c> after a line indicates that the line has no
/// newline; such a line must be the last line of the file.
/// </para>
/// </remarks>
internal static partial class UnifiedPatch
{
    /// <summary>
    /// Returns <paramref name="original"/> with <paramref name="patch"/> applied.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown with <see cref="FileSystemErrorCode.PatchFailed"/> if the patch is malformed or does not apply exactly.</exception>
    public static string Apply(string original, string patch)
    {
        List<string> lines = SplitKeepingNewlines(original);
        string[] patchLines = patch.Split('\n');
        int count = patch.EndsWith('\n') ? patchLines.Length - 1 : patchLines.Length;
        var output = new Output();
        int position = 0;
        int i = 0;
        bool sawHunk = false;
        bool sawOldName = false;
        while (i < count)
        {
            string line = patchLines[i];
            if (line.Length == 0)
            {
                i++;
                continue;
            }

            if (!sawHunk && (line.StartsWith("diff ", StringComparison.Ordinal) || line.StartsWith("index ", StringComparison.Ordinal)
                || line.StartsWith("+++ ", StringComparison.Ordinal)))
            {
                i++;
                continue;
            }

            if (line.StartsWith("--- ", StringComparison.Ordinal) && !sawHunk)
            {
                if (sawOldName)
                {
                    throw Failed("The patch contains more than one file.");
                }

                sawOldName = true;
                i++;
                continue;
            }

            Match header = HunkHeader().Match(line);
            if (!header.Success)
            {
                throw Failed(sawHunk && line.StartsWith("--- ", StringComparison.Ordinal)
                    ? "The patch contains more than one file."
                    : $"Line {i + 1} of the patch is neither a header nor a hunk.");
            }

            int oldStart = Number(header.Groups[1], i);
            int oldCount = header.Groups[2].Success ? Number(header.Groups[2], i) : 1;
            int newCount = header.Groups[4].Success ? Number(header.Groups[4], i) : 1;
            int start = oldCount == 0 ? oldStart : oldStart - 1;
            if (start < position || start > lines.Count)
            {
                throw Failed($"The hunk at line {i + 1} of the patch starts at line {oldStart}, which is out of order or beyond the end of the file.");
            }

            for (; position < start; position++)
            {
                output.Append(lines[position]);
            }

            i++;
            int oldSeen = 0;
            int newSeen = 0;
            while (oldSeen < oldCount || newSeen < newCount)
            {
                if (i >= count)
                {
                    throw Failed("The patch ends inside a hunk.");
                }

                string hunkLine = patchLines[i];
                int lineNumber = i + 1;
                i++;
                char kind = hunkLine.Length == 0 ? ' ' : hunkLine[0];
                string body = hunkLine.Length == 0 ? "" : hunkLine[1..];
                bool noNewline = i < count && patchLines[i].StartsWith('\\');
                if (noNewline)
                {
                    i++;
                }

                string text = noNewline ? body : body + "\n";
                switch (kind)
                {
                    case ' ':
                        Expect(lines, position, text, lineNumber);
                        output.Append(text);
                        position++;
                        oldSeen++;
                        newSeen++;
                        break;
                    case '-':
                        Expect(lines, position, text, lineNumber);
                        position++;
                        oldSeen++;
                        break;
                    case '+':
                        output.Append(text);
                        newSeen++;
                        break;
                    default:
                        throw Failed($"Line {lineNumber} of the patch does not start with ' ', '-' or '+'.");
                }

                if (oldSeen > oldCount || newSeen > newCount)
                {
                    throw Failed($"The hunk ending at line {lineNumber} of the patch has more lines than its header specifies.");
                }
            }

            sawHunk = true;
        }

        if (!sawHunk)
        {
            throw Failed("The patch contains no hunk.");
        }

        for (; position < lines.Count; position++)
        {
            output.Append(lines[position]);
        }

        return output.ToString();
    }

    private static void Expect(List<string> lines, int position, string text, int lineNumber)
    {
        if (position >= lines.Count || !string.Equals(lines[position], text, StringComparison.Ordinal))
        {
            throw Failed($"Line {lineNumber} of the patch does not match line {position + 1} of the file.");
        }
    }

    private static int Number(Group group, int line)
    {
        return int.TryParse(group.ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw Failed($"The hunk header at line {line + 1} of the patch has a number out of range.");
    }

    private static List<string> SplitKeepingNewlines(string text)
    {
        var lines = new List<string>();
        int start = 0;
        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            int next = end < 0 ? text.Length : end + 1;
            lines.Add(text[start..next]);
            start = next;
        }

        return lines;
    }

    private static FileSystemException Failed(string message) => new(FileSystemErrorCode.PatchFailed, message);

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@", RegexOptions.CultureInvariant)]
    private static partial Regex HunkHeader();

    /// <summary>
    /// Collects the patched text and rejects content after a line without a newline.
    /// </summary>
    private sealed class Output
    {
        private readonly StringBuilder _builder = new();
        private bool _ended;

        public void Append(string line)
        {
            if (_ended)
            {
                throw Failed("A line without a newline is not the last line of the result.");
            }

            _builder.Append(line);
            _ended = !line.EndsWith('\n');
        }

        public override string ToString() => _builder.ToString();
    }
}
