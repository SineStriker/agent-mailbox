using System.CommandLine;
using System.Text;

using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Local;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Implements the write commands of <c>mailbox fs</c>, see <c>docs/FileTool.md</c> section 13.
/// </summary>
/// <remarks>
/// The CLI reads local input files named by <c>--from-file</c> with the permissions of the agent,
/// which equals the agent reading them directly. Every change of a root goes through the daemon.
/// </remarks>
internal sealed partial class MailboxCommands
{
    /// <summary>
    /// The largest total content of the writes in one batch of <c>fs sync</c>. Base64 encoding
    /// enlarges it by a third, which keeps a batch well below the frame size limit.
    /// </summary>
    private const int SyncBatchBytes = 3 << 19;

    private async Task<int> FileWriteAsync(LocalClient client, ParseResult parsed, string agent, string sub, CancellationToken cancellationToken)
    {
        RemotePath? path = await ResolveAsync(client, parsed.GetRequiredValue(CliOptions.FirstPath), cancellationToken);
        if (path is null)
        {
            return ExitUsage;
        }

        string? expect = parsed.GetValue(CliOptions.Expect);
        if (expect is not null && (expect.Length != 64 || !expect.All(char.IsAsciiHexDigit)))
        {
            return UsageError($"Invalid --expect '{expect}'. Give the SHA-256 as 64 hexadecimal digits.");
        }

        switch (sub)
        {
            case "write":
                return await WriteFileAsync(client, agent, path, parsed, expect, cancellationToken);

            case "patch":
                string? patch = await ReadInputAsync(parsed, cancellationToken);
                if (patch is null)
                {
                    return ExitUsage;
                }

                return await WriteQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.Patch, Patch: patch, ExpectedSha256: expect), parsed, "patched", cancellationToken);

            case "mkdir":
                return await WriteQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.CreateDirectory, Parents: parsed.GetValue(CliOptions.Parents)), parsed, "created", cancellationToken);

            case "rm":
                return await WriteQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.Delete, ExpectedSha256: expect), parsed, "deleted", cancellationToken);

            case "mv":
                RemotePath? destination = await ResolveAsync(client, parsed.GetRequiredValue(CliOptions.SecondPath), cancellationToken);
                if (destination is null)
                {
                    return ExitUsage;
                }

                if (destination.Machine != path.Machine || destination.Root != path.Root)
                {
                    return UsageError("fs mv moves a file within one root. Use fs sync or fs write to copy between roots or machines.");
                }

                return await WriteQueryAsync(client, agent, path, new FileQuery(path.Root, path.Path, FileOperation.Move, Destination: destination.Path), parsed, "moved", cancellationToken);

            default:
                RemotePath? target = await ResolveAsync(client, parsed.GetRequiredValue(CliOptions.SecondPath), cancellationToken);
                return target is null ? ExitUsage : await SyncAsync(client, agent, path, target, parsed.GetValue(CliOptions.DryRun), cancellationToken);
        }
    }

    private async Task<int> WriteFileAsync(LocalClient client, string agent, RemotePath path, ParseResult parsed, string? expect, CancellationToken cancellationToken)
    {
        if (parsed.GetValue(CliOptions.FromFile) is null)
        {
            return UsageError("fs write requires --from-file <file|->.");
        }

        if (expect is not null && parsed.GetValue(CliOptions.New))
        {
            return UsageError("--expect and --new exclude each other.");
        }

        byte[]? content = await ReadInputBytesAsync(parsed, cancellationToken);
        if (content is null)
        {
            return ExitUsage;
        }

        if (content.Length > ProtocolConstants.MaxWriteBytes)
        {
            _error.WriteLine($"mailbox: the content is {content.Length} bytes, larger than the write limit of {ProtocolConstants.MaxWriteBytes} bytes.");
            return ExitRejected;
        }

        if (expect is null && !parsed.GetValue(CliOptions.New))
        {
            // Without --expect or --new, the current hash is taken, so that a change after this point still conflicts.
            LocalResponse status = await client.SendAsync(new FileRequest(agent, path.Machine, new FileQuery(path.Root, path.Path, FileOperation.Stat)), cancellationToken);
            switch (status)
            {
                case FileResponse { Result.Status: { Kind: FileEntryKind.File, Sha256: { } sha256 } }:
                    expect = sha256;
                    break;
                case ErrorResponse { Code: ErrorCodes.NotFound }:
                    break;
                case FileResponse { Result.Status: { } other }:
                    _error.WriteLine($"mailbox: {path} is a {KindText(other.Kind)}, not a regular file within the hashing limit.");
                    return ExitRejected;
                default:
                    return Print(status, json: false);
            }
        }

        var query = new FileQuery(path.Root, path.Path, FileOperation.Write, Content: content, ExpectedSha256: expect);
        return await WriteQueryAsync(client, agent, path, query, parsed, expect is null ? "created" : "replaced", cancellationToken);
    }

    private async Task<int> WriteQueryAsync(LocalClient client, string agent, RemotePath path, FileQuery query, ParseResult parsed, string verb, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(new FileRequest(agent, path.Machine, query), cancellationToken);
        if (parsed.GetValue(CliOptions.Json) || response is not FileResponse { Result: { } result })
        {
            return Print(response, parsed);
        }

        if (result.PendingReview is { } writeId)
        {
            _out.WriteLine($"pending review: write {writeId}. The outcome arrives as a message from review@hub.");
            return 0;
        }

        string shown = query.Operation == FileOperation.Move ? new RemotePath(path.Machine, path.Root, query.Destination!).ToString() : path.ToString();
        _out.WriteLine(result.Sha256 is null ? $"{verb} {shown}" : $"{verb} {shown} sha256 {result.Sha256}");
        return 0;
    }

    private async Task<string?> ReadInputAsync(ParseResult parsed, CancellationToken cancellationToken)
    {
        byte[]? bytes = await ReadInputBytesAsync(parsed, cancellationToken);
        return bytes is null ? null : Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Reads the file named by <c>--from-file</c>, or the standard input as UTF-8 text for <c>-</c>.
    /// </summary>
    private async Task<byte[]?> ReadInputBytesAsync(ParseResult parsed, CancellationToken cancellationToken)
    {
        string? file = parsed.GetValue(CliOptions.FromFile);
        if (file is null)
        {
            UsageError("This command requires --from-file <file|->.");
            return null;
        }

        if (file == "-")
        {
            return Encoding.UTF8.GetBytes(await _in.ReadToEndAsync(cancellationToken));
        }

        try
        {
            return await File.ReadAllBytesAsync(file, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            UsageError($"Cannot read '{file}': {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Copies the files of <paramref name="source"/> whose content differs to <paramref name="target"/>.
    /// </summary>
    /// <remarks>
    /// Both sides are listed with hashes, therefore unchanged files are neither read nor sent. Missing
    /// directories are created, and files that exist only in the target are kept. The writes go in
    /// batches, each of which replaces a file only if it still has the hash seen in the listing.
    /// </remarks>
    private async Task<int> SyncAsync(LocalClient client, string agent, RemotePath source, RemotePath target, bool dryRun, CancellationToken cancellationToken)
    {
        SyncTree? sourceTree = await ListTreeAsync(client, agent, source, cancellationToken);
        if (sourceTree is null)
        {
            return ExitRejected;
        }

        SyncTree targetTree;
        if (sourceTree.Single)
        {
            targetTree = await ListTreeAsync(client, agent, target, cancellationToken, missingIsEmpty: true) ?? SyncTree.Empty;
        }
        else
        {
            SyncTree? listed = await ListTreeAsync(client, agent, target, cancellationToken, missingIsEmpty: true);
            if (listed is null)
            {
                return ExitRejected;
            }

            if (listed.Single)
            {
                _error.WriteLine($"mailbox: {target} is a file, but {source} is a directory.");
                return ExitRejected;
            }

            targetTree = listed;
        }

        var plan = new List<SyncStep>();
        int failures = 0;
        if (!sourceTree.Single && !targetTree.Exists && target.Path != ".")
        {
            plan.Add(new SyncStep(SyncAction.CreateDirectory, "", null, null));
        }

        foreach ((string relative, FileEntryInfo entry) in sourceTree.Entries)
        {
            targetTree.Entries.TryGetValue(relative, out FileEntryInfo? existing);
            switch (entry.Kind)
            {
                case FileEntryKind.Directory when existing is null:
                    plan.Add(new SyncStep(SyncAction.CreateDirectory, relative, null, null));
                    break;
                case FileEntryKind.Directory when existing.Kind != FileEntryKind.Directory:
                    failures += Skip(Join(target, relative), $"is a {KindText(existing.Kind)} in the target");
                    break;
                case FileEntryKind.Directory:
                    break;
                case FileEntryKind.File when entry.Sha256 is null:
                    failures += Skip(Join(source, relative, sourceTree), "is larger than the hashing limit of its machine");
                    break;
                case FileEntryKind.File when entry.Size > ProtocolConstants.MaxWriteBytes:
                    failures += Skip(Join(source, relative, sourceTree), $"is larger than the write limit of {ProtocolConstants.MaxWriteBytes} bytes");
                    break;
                case FileEntryKind.File when existing is null:
                    plan.Add(new SyncStep(SyncAction.Create, relative, entry.Sha256, null));
                    break;
                case FileEntryKind.File when existing.Kind != FileEntryKind.File:
                    failures += Skip(Join(target, relative), $"is a {KindText(existing.Kind)} in the target");
                    break;
                case FileEntryKind.File when existing.Sha256 is null:
                    failures += Skip(Join(target, relative), "is larger than the hashing limit of its machine");
                    break;
                case FileEntryKind.File when !string.Equals(existing.Sha256, entry.Sha256, StringComparison.OrdinalIgnoreCase):
                    plan.Add(new SyncStep(SyncAction.Update, relative, entry.Sha256, existing.Sha256));
                    break;
                case FileEntryKind.File:
                    break;
                default:
                    _error.WriteLine($"mailbox: skipped {Join(source, relative, sourceTree)}: a {KindText(entry.Kind)} is not copied.");
                    break;
            }
        }

        int extra = targetTree.Entries.Count(pair => pair.Value.Kind == FileEntryKind.File && !sourceTree.Entries.ContainsKey(pair.Key));
        if (extra > 0)
        {
            _error.WriteLine($"mailbox: {extra} files exist only in {target}. fs sync does not delete files.");
        }

        if (plan.Count == 0)
        {
            _out.WriteLine(failures == 0 ? "Up to date." : "Nothing to copy.");
            return failures == 0 ? 0 : ExitRejected;
        }

        if (dryRun)
        {
            foreach (SyncStep step in plan)
            {
                _out.WriteLine($"{ActionText(step.Action)} {Join(target, step.Relative)}");
            }

            return failures == 0 ? 0 : ExitRejected;
        }

        var batch = new List<(SyncStep Step, FileQuery Query)>();
        long batchBytes = 0;
        foreach (SyncStep step in plan)
        {
            if (step.Action == SyncAction.CreateDirectory)
            {
                batch.Add((step, new FileQuery(target.Root, TargetPath(target, step.Relative), FileOperation.CreateDirectory, Parents: true)));
                continue;
            }

            (byte[]? content, int exitCode) = await ReadAllAsync(client, agent, sourceTree.Single ? source : SourcePath(source, step.Relative), cancellationToken);
            if (content is null)
            {
                failures++;
                continue;
            }

            if (!string.Equals(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)), step.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                failures += Skip(Join(source, step.Relative, sourceTree), "changed after it was listed");
                continue;
            }

            if (batch.Count > 0 && (batchBytes + content.Length > SyncBatchBytes || batch.Count >= ProtocolConstants.MaxBatchOperations))
            {
                failures += await SendBatchAsync(client, agent, target, batch, cancellationToken);
                batch.Clear();
                batchBytes = 0;
            }

            batch.Add((step, new FileQuery(target.Root, TargetPath(target, step.Relative), FileOperation.Write, Content: content, ExpectedSha256: step.TargetSha256)));
            batchBytes += content.Length;
        }

        if (batch.Count > 0)
        {
            failures += await SendBatchAsync(client, agent, target, batch, cancellationToken);
        }

        return failures == 0 ? 0 : ExitRejected;
    }

    private async Task<int> SendBatchAsync(LocalClient client, string agent, RemotePath target, List<(SyncStep Step, FileQuery Query)> batch, CancellationToken cancellationToken)
    {
        var query = new FileQuery(target.Root, target.Path, FileOperation.Batch, Operations: batch.Select(b => b.Query).ToList());
        LocalResponse response = await client.SendAsync(new FileRequest(agent, target.Machine, query), cancellationToken);
        if (response is not FileResponse { Result.Results: { } entries } || entries.Count != batch.Count)
        {
            Print(response, json: false);
            return batch.Count;
        }

        int failures = 0;
        for (int i = 0; i < entries.Count; i++)
        {
            string shown = Join(target, batch[i].Step.Relative);
            if (entries[i].Error is { } error)
            {
                _error.WriteLine($"mailbox: {ActionText(batch[i].Step.Action)} {shown} failed: {error}: {entries[i].Detail}");
                failures++;
            }
            else if (entries[i].Result?.PendingReview is { } writeId)
            {
                _out.WriteLine($"{ActionText(batch[i].Step.Action)} {shown}: pending review (write {writeId})");
            }
            else
            {
                _out.WriteLine($"{ActionText(batch[i].Step.Action)} {shown}");
            }
        }

        return failures;
    }

    /// <summary>
    /// Lists <paramref name="path"/> with hashes, keyed by the path relative to it. A file is listed as one entry with the empty key.
    /// </summary>
    private async Task<SyncTree?> ListTreeAsync(LocalClient client, string agent, RemotePath path, CancellationToken cancellationToken, bool missingIsEmpty = false)
    {
        LocalResponse status = await client.SendAsync(new FileRequest(agent, path.Machine, new FileQuery(path.Root, path.Path, FileOperation.Stat)), cancellationToken);
        if (missingIsEmpty && status is ErrorResponse { Code: ErrorCodes.NotFound })
        {
            return SyncTree.Empty;
        }

        if (status is not FileResponse { Result.Status: { } info })
        {
            Print(status, json: false);
            return null;
        }

        if (info.Kind != FileEntryKind.Directory)
        {
            return new SyncTree(true, true, new Dictionary<string, FileEntryInfo>(StringComparer.Ordinal) { [""] = info });
        }

        var query = new FileQuery(path.Root, path.Path, FileOperation.List, Depth: int.MaxValue, Hashes: true);
        LocalResponse response = await client.SendAsync(new FileRequest(agent, path.Machine, query), cancellationToken);
        if (response is not FileResponse { Result: { Entries: { } entries } result })
        {
            Print(response, json: false);
            return null;
        }

        if (result.Truncated)
        {
            _error.WriteLine($"mailbox: the listing of {path} was truncated at a limit of its machine. Synchronize a smaller directory.");
            return null;
        }

        string prefix = path.Path == "." ? "" : path.Path.TrimEnd('/') + "/";
        var map = new Dictionary<string, FileEntryInfo>(StringComparer.Ordinal);
        foreach (FileEntryInfo entry in entries)
        {
            map[entry.Path.StartsWith(prefix, StringComparison.Ordinal) ? entry.Path[prefix.Length..] : entry.Path] = entry;
        }

        return new SyncTree(true, false, map);
    }

    private int Skip(string path, string reason)
    {
        _error.WriteLine($"mailbox: skipped {path}: it {reason}.");
        return 1;
    }

    private static string TargetPath(RemotePath target, string relative) =>
        relative.Length == 0 ? target.Path : target.Path == "." ? relative : target.Path.TrimEnd('/') + "/" + relative;

    private static RemotePath SourcePath(RemotePath source, string relative) => source with { Path = TargetPath(source, relative) };

    private static string Join(RemotePath root, string relative, SyncTree? tree = null) =>
        (tree is { Single: true } ? root : root with { Path = TargetPath(root, relative) }).ToString();

    private static string ActionText(SyncAction action) => action switch
    {
        SyncAction.CreateDirectory => "mkdir",
        SyncAction.Create => "create",
        _ => "update",
    };

    private enum SyncAction
    {
        CreateDirectory,
        Create,
        Update,
    }

    /// <summary>
    /// One change of a synchronization.
    /// </summary>
    /// <param name="Action">The change.</param>
    /// <param name="Relative">The path relative to the synchronized directories, or empty for the directory or file itself.</param>
    /// <param name="Sha256">The SHA-256 of the source file.</param>
    /// <param name="TargetSha256">The SHA-256 of the target file to replace, or <see langword="null"/> if it must not exist.</param>
    private sealed record SyncStep(SyncAction Action, string Relative, string? Sha256, string? TargetSha256);

    /// <summary>
    /// The listing of one side of a synchronization.
    /// </summary>
    /// <param name="Exists">Whether the path exists.</param>
    /// <param name="Single">Whether the path is a single entry other than a directory.</param>
    /// <param name="Entries">The entries keyed by the path relative to the listed path.</param>
    private sealed record SyncTree(bool Exists, bool Single, Dictionary<string, FileEntryInfo> Entries)
    {
        public static SyncTree Empty { get; } = new(false, false, new Dictionary<string, FileEntryInfo>(StringComparer.Ordinal));
    }
}
