using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using AgentMailbox.Foundation.Text;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Local;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Implements the read commands of <c>mailbox fs</c>, see <c>docs/FileTool.md</c> section 10.
/// </summary>
/// <remarks>
/// Every operation goes to the local daemon. The daemon performs an operation on its own machine and
/// forwards any other through the hub, therefore local and remote paths have the same permissions and
/// audit. The CLI never opens a file itself. Paths in the output are relative to the root, so that
/// they can be passed to a later command as <c>machine:root/path</c>.
/// </remarks>
internal sealed partial class MailboxCommands
{
    private async Task<int> FilesAsync(LocalClient client, CliArguments parsed, string agent, CancellationToken cancellationToken)
    {
        List<string> args = parsed.Positional;
        string? sub = args.Count > 1 ? args[1] : null;
        int expected = sub switch
        {
            "stat" or "ls" or "tree" or "cat" or "write" or "patch" or "mkdir" or "rm" => 3,
            "grep" or "diff" or "mv" or "sync" => 4,
            _ => -1,
        };
        if (expected < 0 || args.Count != expected)
        {
            return UsageError("Use mailbox fs stat|ls|tree|cat|write|patch|mkdir|rm <machine:root/path>, mailbox fs grep <machine:root/path> <pattern>, or mailbox fs diff|mv|sync <path> <path>. See mailbox --help.");
        }

        if (sub is "write" or "patch" or "mkdir" or "rm" or "mv" or "sync")
        {
            if (parsed.Has("--json") && sub == "sync")
            {
                return UsageError("--json is not supported by fs sync.");
            }

            return await FileWriteAsync(client, parsed, agent, sub, cancellationToken);
        }

        if (parsed.Has("--json") && (sub == "diff" || (sub == "cat" && parsed.Value("--lines") is null)))
        {
            return UsageError($"--json is not supported by fs {sub}{(sub == "cat" ? " without --lines" : "")}.");
        }

        RemotePath? path = await ResolveAsync(client, args[2], cancellationToken);
        if (path is null)
        {
            return ExitUsage;
        }

        switch (sub)
        {
            case "stat":
                return await FileQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.Stat), parsed, cancellationToken);

            case "ls":
                return await FileQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.List, Depth: 1, Details: parsed.Has("-l")), parsed, cancellationToken);

            case "tree":
                int depth = int.MaxValue;
                string? depthText = parsed.Value("--depth");
                if (depthText is not null && (!int.TryParse(depthText, NumberStyles.None, CultureInfo.InvariantCulture, out depth) || depth < 1))
                {
                    return UsageError($"Invalid --depth '{depthText}'.");
                }

                return await FileQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.List, Depth: depth), parsed, cancellationToken);

            case "cat":
                return parsed.Value("--lines") is { } lines
                    ? await CatLinesAsync(client, agent, path, lines, parsed, cancellationToken)
                    : await CatAsync(client, agent, path, cancellationToken);

            case "grep":
                var search = new FileQuery(path.Root, path.Path, FileOperation.Search,
                    Pattern: args[3],
                    Literal: parsed.Has("-F") || parsed.Has("--fixed-strings"),
                    IgnoreCase: parsed.Has("-i") || parsed.Has("--ignore-case"),
                    Include: parsed.Value("--glob"));
                return await FileQueryAsync(client, agent, path, search, parsed, cancellationToken);

            default:
                RemotePath? other = await ResolveAsync(client, args[3], cancellationToken);
                return other is null ? ExitUsage : await DiffAsync(client, agent, path, other, cancellationToken);
        }
    }

    /// <summary>
    /// Parses <paramref name="text"/> and fills in the identifier of the local machine for <c>:root/path</c>.
    /// </summary>
    private async Task<RemotePath?> ResolveAsync(LocalClient client, string text, CancellationToken cancellationToken)
    {
        if (RemotePath.TryParse(text) is not { } path)
        {
            UsageError($"Invalid path '{text}'. Use machine:root/path, or :root/path for this machine.");
            return null;
        }

        if (!path.IsLocal)
        {
            return path;
        }

        LocalResponse status = await client.SendAsync(new StatusRequest(), cancellationToken);
        return path.WithMachine(((StatusResponse)status).MachineId);
    }

    private async Task<int> FileQueryAsync(LocalClient client, string agent, RemotePath path, FileQuery query, CliArguments parsed, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(new FileRequest(agent, path.Machine, query), cancellationToken);
        if (parsed.Has("--json") || response is not FileResponse { Result: { } result })
        {
            return Print(response, parsed);
        }

        switch (query.Operation)
        {
            case FileOperation.Stat:
                FileEntryInfo status = result.Status!;
                _out.WriteLine($"path:     {status.Path}");
                _out.WriteLine($"type:     {KindText(status.Kind)}");
                if (status.Size is long size)
                {
                    _out.WriteLine($"size:     {size}");
                }

                if (status.ModifiedAt is { } modified)
                {
                    _out.WriteLine($"modified: {Date(modified)}");
                }

                if (status.Sha256 is not null)
                {
                    _out.WriteLine($"sha256:   {status.Sha256}");
                }

                break;

            case FileOperation.List:
                foreach (FileEntryInfo entry in result.Entries!)
                {
                    if (!query.Details)
                    {
                        _out.WriteLine(entry.Path + KindSuffix(entry.Kind));
                        continue;
                    }

                    string sizeText = entry.Size?.ToString(CultureInfo.InvariantCulture) ?? "-";
                    string modifiedText = entry.ModifiedAt is { } at ? Date(at) : "-";
                    _out.WriteLine($"{KindLetter(entry.Kind)} {sizeText,12} {modifiedText,-16} {entry.Path}");
                }

                break;

            case FileOperation.Search:
                foreach (FileMatch match in result.Matches!)
                {
                    _out.WriteLine($"{match.Path}:{match.Line}:{match.Text}");
                }

                if (result.FilesSkipped > 0)
                {
                    _error.WriteLine($"mailbox: {result.FilesSkipped} binary, large or unreadable files were skipped.");
                }

                break;
        }

        if (result.Truncated)
        {
            _error.WriteLine("mailbox: the result was truncated at a limit of the target machine. Narrow the path or the pattern.");
        }

        return 0;
    }

    private async Task<int> CatLinesAsync(LocalClient client, string agent, RemotePath path, string range, CliArguments parsed, CancellationToken cancellationToken)
    {
        if (!TryParseRange(range, out int first, out int? last))
        {
            return UsageError($"Invalid --lines '{range}'. Use <first>-<last>, <first>- or <line>.");
        }

        var query = new FileQuery(path.Root, path.Path, FileOperation.ReadLines, FirstLine: first, LastLine: last);
        LocalResponse response = await client.SendAsync(new FileRequest(agent, path.Machine, query), cancellationToken);
        if (parsed.Has("--json") || response is not FileResponse { Result: { } result })
        {
            return Print(response, parsed);
        }

        bool numbered = parsed.Has("-n");
        IReadOnlyList<string> lines = result.Lines!;
        for (int i = 0; i < lines.Count; i++)
        {
            _out.WriteLine(numbered ? $"{result.FirstLine + i,6}\t{lines[i]}" : lines[i]);
        }

        if (result.Truncated)
        {
            int next = (result.FirstLine ?? first) + lines.Count;
            _error.WriteLine($"mailbox: output stopped at the size limit. Continue with --lines {next}-.");
        }

        return 0;
    }

    private async Task<int> CatAsync(LocalClient client, string agent, RemotePath path, CancellationToken cancellationToken)
    {
        (byte[]? content, int exitCode) = await ReadAllAsync(client, agent, path, cancellationToken);
        if (content is null)
        {
            return exitCode;
        }

        if (IsBinary(content))
        {
            _error.WriteLine($"mailbox: {path} is a binary file. fs cat prints text only; fs stat reports its size and SHA-256.");
            return ExitRejected;
        }

        _out.Write(Encoding.UTF8.GetString(content));
        return 0;
    }

    private async Task<int> DiffAsync(LocalClient client, string agent, RemotePath oldPath, RemotePath newPath, CancellationToken cancellationToken)
    {
        (byte[]? oldContent, int oldExit) = await ReadAllAsync(client, agent, oldPath, cancellationToken);
        if (oldContent is null)
        {
            return oldExit;
        }

        (byte[]? newContent, int newExit) = await ReadAllAsync(client, agent, newPath, cancellationToken);
        if (newContent is null)
        {
            return newExit;
        }

        if (IsBinary(oldContent) || IsBinary(newContent))
        {
            if (!oldContent.AsSpan().SequenceEqual(newContent))
            {
                _out.WriteLine($"Binary files {oldPath} and {newPath} differ");
            }

            return 0;
        }

        _out.Write(UnifiedDiff.Format(Encoding.UTF8.GetString(oldContent), Encoding.UTF8.GetString(newContent), oldPath.ToString(), newPath.ToString()));
        return 0;
    }

    /// <summary>
    /// Reads a whole file in chunks and verifies the chunks against the SHA-256 of the file.
    /// </summary>
    /// <returns>The content, or <see langword="null"/> and the exit code after an error was printed.</returns>
    private async Task<(byte[]? Content, int ExitCode)> ReadAllAsync(LocalClient client, string agent, RemotePath path, CancellationToken cancellationToken)
    {
        var content = new MemoryStream();
        string? sha256 = null;
        long size = 0;
        do
        {
            var query = new FileQuery(path.Root, path.Path, FileOperation.Read, Offset: content.Length);
            LocalResponse response = await client.SendAsync(new FileRequest(agent, path.Machine, query), cancellationToken);
            if (response is not FileResponse { Result: { Data: { } data } result })
            {
                return (null, Print(response, NoOptions));
            }

            // Every chunk reports the hash of the whole file. A different hash means that the file changed between chunks.
            if (sha256 is not null && result.Sha256 != sha256)
            {
                return (null, ChangedDuringRead(path));
            }

            sha256 = result.Sha256;
            size = result.Size ?? 0;
            if (data.Length == 0 && content.Length < size)
            {
                return (null, ChangedDuringRead(path));
            }

            content.Write(data);
        }
        while (content.Length < size);

        byte[] bytes = content.ToArray();
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != sha256)
        {
            return (null, ChangedDuringRead(path));
        }

        return (bytes, 0);
    }

    private int ChangedDuringRead(RemotePath path)
    {
        _error.WriteLine($"mailbox: {path} changed while it was read. Run the command again.");
        return ExitRejected;
    }

    /// <summary>
    /// Returns whether <paramref name="content"/> contains a NUL byte in its first 8000 bytes, the rule that the search of the daemon applies.
    /// </summary>
    private static bool IsBinary(byte[] content) => content.AsSpan(0, Math.Min(content.Length, 8_000)).Contains((byte)0);

    /// <summary>
    /// Parses <c>first-last</c>, <c>first-</c> or <c>line</c>.
    /// </summary>
    internal static bool TryParseRange(string text, out int first, out int? last)
    {
        last = null;
        int dash = text.IndexOf('-', StringComparison.Ordinal);
        string firstText = dash < 0 ? text : text[..dash];
        if (!int.TryParse(firstText, NumberStyles.None, CultureInfo.InvariantCulture, out first) || first < 1)
        {
            return false;
        }

        if (dash < 0)
        {
            last = first;
            return true;
        }

        string lastText = text[(dash + 1)..];
        if (lastText.Length == 0)
        {
            return true;
        }

        if (!int.TryParse(lastText, NumberStyles.None, CultureInfo.InvariantCulture, out int end) || end < first)
        {
            return false;
        }

        last = end;
        return true;
    }

    private static string KindText(FileEntryKind kind) => kind switch
    {
        FileEntryKind.File => "file",
        FileEntryKind.Directory => "directory",
        FileEntryKind.SymbolicLink => "symlink (not followed)",
        _ => "other",
    };

    private static char KindLetter(FileEntryKind kind) => kind switch
    {
        FileEntryKind.File => '-',
        FileEntryKind.Directory => 'd',
        FileEntryKind.SymbolicLink => 'l',
        _ => '?',
    };

    private static string KindSuffix(FileEntryKind kind) => kind switch
    {
        FileEntryKind.Directory => "/",
        FileEntryKind.SymbolicLink => "@",
        FileEntryKind.Other => "?",
        _ => "",
    };
}
