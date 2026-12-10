using System.Text;

using AgentMailbox.FileSystem;
using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Paths;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Text;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Daemon.Files;

/// <summary>
/// Checks write operations without changing any file and describes their effect for the reviewer,
/// see <c>docs/FileTool.md</c> section 12.2.
/// </summary>
/// <remarks>
/// <para>
/// A preview performs every check of the operation: write access, the deny list, the path rules,
/// the expected hash and the exact application of a patch. An operation that would fail therefore
/// fails before an owner reviews it.
/// </para>
/// <para>
/// The current content of a file appears in the preview only if the requesting machine has read
/// access to the root. Otherwise the reviewer, and through a later rejection comment the requesting
/// agent, could learn content that the requesting machine cannot read. Without read access a write
/// is shown as its new content and a patch as the patch itself, both of which the requester supplied.
/// </para>
/// </remarks>
internal sealed class FilePreviewer
{
    /// <summary>
    /// The largest preview of one operation, in characters.
    /// </summary>
    internal const int MaxPreviewChars = 256 * 1024;

    /// <summary>
    /// The largest total of the previews of one request, in characters, which keeps the review item below the size limit of a message body.
    /// </summary>
    internal const int MaxTotalPreviewChars = 768 * 1024;

    private const int BinaryProbeBytes = 8_000;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly RootSet _roots;
    private readonly FileLimits _limits;
    private int _remaining = MaxTotalPreviewChars;

    public FilePreviewer(RootSet roots, FileLimits limits)
    {
        _roots = roots;
        _limits = limits;
    }

    /// <summary>
    /// Returns the preview of the write operation or batch <paramref name="query"/> of <paramref name="source"/>.
    /// </summary>
    /// <exception cref="FileSystemException">Thrown if the root is not writable by the source or the single operation fails its checks.</exception>
    /// <exception cref="ArgumentException">Thrown if the query is not a valid write operation.</exception>
    public FileOutcome Preview(string source, FileQuery query)
    {
        if (!query.Operation.IsWrite())
        {
            throw new ArgumentException("Only write operations have a preview.");
        }

        FileRoot root = _roots.Get(query.Root, source, RootAccess.Write);
        bool canRead = root.Allows(source, RootAccess.Read);
        var writer = new FileWriter(root, _limits);
        if (query.Operation != FileOperation.Batch)
        {
            return new FileOutcome(PreviewOne(writer, query, canRead));
        }

        FileService.CheckBatch(query);
        var entries = new List<FileBatchEntry>();
        foreach (FileQuery operation in query.Operations!)
        {
            try
            {
                entries.Add(new FileBatchEntry(PreviewOne(writer, operation, canRead)));
            }
            catch (FileSystemException ex)
            {
                entries.Add(new FileBatchEntry(Error: FileService.CodeOf(ex.Code), Detail: ex.Message));
            }
            catch (ArgumentException ex)
            {
                entries.Add(new FileBatchEntry(Error: ErrorCodes.InvalidRequest, Detail: ex.Message));
            }
        }

        return new FileOutcome(new FileResult(Results: entries));
    }

    private FileResult PreviewOne(FileWriter writer, FileQuery query, bool canRead)
    {
        RelativePath path = RelativePath.Parse(query.Path);
        string shown = $"{query.Root}/{path}";
        switch (query.Operation)
        {
            case FileOperation.Write:
                {
                    WritePlan plan = writer.PlanWrite(path, query.Content ?? throw new ArgumentException("content is required."), query.ExpectedSha256);
                    string text = Describe(plan, shown, canRead, fallback: null);
                    return Result(path, plan, $"write {shown}\n{text}");
                }

            case FileOperation.Patch:
                {
                    string patch = query.Patch ?? throw new ArgumentException("patch is required.");
                    WritePlan plan = writer.PlanPatch(path, patch, query.ExpectedSha256);
                    string text = Describe(plan, shown, canRead, fallback: patch);
                    return Result(path, plan, $"patch {shown}\n{text}");
                }

            case FileOperation.CreateDirectory:
                writer.PlanCreateDirectory(path);
                return new FileResult(Status: new FileEntryInfo(path.ToString(), FileEntryKind.Directory), Preview: Limit($"mkdir {(query.Parents ? "-p " : "")}{shown}\n"));

            case FileOperation.Move:
                {
                    RelativePath destination = RelativePath.Parse(query.Destination ?? throw new ArgumentException("destination is required."));
                    WritePlan plan = writer.PlanMove(path, destination);
                    return Result(path, plan, $"move {shown} to {query.Root}/{destination} (sha256 {plan.Sha256Before}, {plan.Before!.Length} bytes)\n");
                }

            case FileOperation.Delete:
                {
                    WritePlan plan = writer.PlanDelete(path, query.ExpectedSha256);
                    return Result(path, plan, $"delete {shown} (sha256 {plan.Sha256Before}, {plan.Before!.Length} bytes)\n");
                }

            default:
                throw new ArgumentException($"Unsupported operation {query.Operation}.");
        }
    }

    private FileResult Result(RelativePath path, WritePlan plan, string preview) =>
        new(Status: new FileEntryInfo(path.ToString(), FileEntryKind.File), PreviousSha256: plan.Sha256Before, Preview: Limit(preview));

    /// <summary>
    /// Describes the change from <see cref="WritePlan.Before"/> to <see cref="WritePlan.After"/> as a unified diff.
    /// </summary>
    private static string Describe(WritePlan plan, string shown, bool canRead, string? fallback)
    {
        byte[] after = plan.After ?? [];
        string? afterText = Text(after);
        string? beforeText = plan.Before is null ? "" : Text(plan.Before);
        if (afterText is null || beforeText is null)
        {
            return $"Binary content, {after.Length} bytes, sha256 {Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(after))}.\n";
        }

        if (plan.Before is not null && !canRead)
        {
            return "The current content is not shown, because the requesting machine has no read access to this root.\n"
                + (fallback ?? UnifiedDiff.Format("", afterText, "/dev/null", shown));
        }

        string diff = UnifiedDiff.Format(beforeText, afterText, plan.Before is null ? "/dev/null" : shown, shown);
        return diff.Length == 0 ? "The content does not change.\n" : diff;
    }

    private static string? Text(byte[] content)
    {
        if (content.AsSpan(0, Math.Min(content.Length, BinaryProbeBytes)).Contains((byte)0))
        {
            return null;
        }

        try
        {
            return StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// Cuts a preview at the limits of one operation and of the request, and states how much was omitted.
    /// </summary>
    private string Limit(string preview)
    {
        int allowed = Math.Min(MaxPreviewChars, _remaining);
        if (preview.Length <= allowed)
        {
            _remaining -= preview.Length;
            return preview;
        }

        string cut = preview[..Math.Max(0, allowed)];
        _remaining -= cut.Length;
        return cut + $"\n[Preview truncated: {preview.Length - cut.Length} of {preview.Length} characters are not shown. The write applies the full content.]\n";
    }
}
