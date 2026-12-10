using System.Text.Json;

using AgentMailbox.Daemon.Storage;
using AgentMailbox.FileSystem;
using AgentMailbox.FileSystem.Operations;
using AgentMailbox.FileSystem.Paths;
using AgentMailbox.FileSystem.Roots;
using AgentMailbox.Foundation.Text;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Daemon.Files;

/// <summary>
/// Performs the file operations requested by local agents and by other machines, and records each one in the audit log.
/// </summary>
/// <remarks>
/// <para>
/// This class is the only place where the daemon decides file permissions, as required by
/// <c>docs/Design.md</c> section 6.2. A request from another machine reaches it only through the
/// hub, which sets the requesting machine from the authenticated session. A request of a local agent
/// is checked with the identifier of this machine as the requesting machine.
/// </para>
/// <para>
/// Every operation is read-only in milestone M3, therefore every request requires read access.
/// </para>
/// </remarks>
internal sealed class FileService
{
    /// <summary>
    /// The number of operations that run at the same time. Further requests wait.
    /// </summary>
    private const int MaxConcurrency = 4;

    /// <summary>
    /// The space reserved in a frame for the fields around the result.
    /// </summary>
    private const int FrameOverheadBytes = 64 * 1024;

    private const int MaxPatternLength = 1_000;

    private readonly RootSet _roots;
    private readonly FileLimits _limits;
    private readonly RequestRateLimiter _rateLimiter;
    private readonly AuditLog _audit;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _concurrency = new(MaxConcurrency, MaxConcurrency);

    /// <summary>
    /// Initializes a service for <paramref name="roots"/>.
    /// </summary>
    public FileService(RootSet roots, FileLimits limits, int maxRequestsPerMinute, AuditLog audit, TimeProvider time)
    {
        _roots = roots;
        _limits = limits;
        _rateLimiter = new RequestRateLimiter(maxRequestsPerMinute, time);
        _audit = audit;
        _time = time;
    }

    /// <summary>
    /// Performs <paramref name="query"/> for <paramref name="agent"/> on <paramref name="source"/> and records it in the audit log.
    /// </summary>
    public async Task<FileOutcome> ExecuteAsync(string source, string agent, FileQuery query, CancellationToken cancellationToken, string? writeId = null)
    {
        FileOutcome outcome;
        if (!Identifier.IsValid(source) || !Identifier.IsValid(agent))
        {
            outcome = FileOutcome.Fail(ErrorCodes.InvalidRequest, "The requesting machine or agent is not a valid identifier.");
        }
        else if (!_rateLimiter.TryAcquire(source))
        {
            outcome = FileOutcome.Fail(ErrorCodes.RateLimited, $"Machine {source} exceeded the limit of file requests per minute.");
        }
        else
        {
            await _concurrency.WaitAsync(cancellationToken);
            try
            {
                outcome = await Task.Run(() => Execute(source, query, cancellationToken), cancellationToken);
            }
            finally
            {
                _concurrency.Release();
            }
        }

        if (query.Operation == FileOperation.Batch && outcome.Result?.Results is { } entries && query.Operations is { } operations)
        {
            // A batch is audited as its operations, because each changes a file on its own.
            for (int i = 0; i < entries.Count; i++)
            {
                Audit(source, agent, operations[i], entries[i].Error, entries[i].Result, query.Preview, writeId);
            }
        }
        else
        {
            Audit(source, agent, query, outcome.Error, outcome.Result, query.Preview, writeId);
        }

        return outcome;
    }

    private void Audit(string source, string agent, FileQuery query, string? error, FileResult? result, bool preview = false, string? writeId = null)
    {
        _audit.Append(new AuditEntry(
            _time.GetUtcNow(),
            source,
            agent,
            Truncate(query.Root),
            OperationName(query.Operation),
            Truncate(query.Path),
            error ?? (preview ? "preview" : "ok"),
            result?.Sha256 ?? result?.Status?.Sha256,
            result?.PreviousSha256,
            query.Operation == FileOperation.Move ? Truncate(query.Destination) : null,
            writeId));
    }

    private FileOutcome Execute(string source, FileQuery query, CancellationToken cancellationToken)
    {
        try
        {
            if (query.Preview)
            {
                return new FilePreviewer(_roots, _limits).Preview(source, query);
            }

            if (query.Operation == FileOperation.Batch)
            {
                return Batch(source, query);
            }

            if (query.Operation.IsWrite())
            {
                return Write(source, query);
            }

            FileRoot root = _roots.Get(query.Root, source, RootAccess.Read);
            RelativePath path = RelativePath.Parse(query.Path);
            var reader = new FileReader(root, _limits);
            FileResult result = query.Operation switch
            {
                FileOperation.Stat => new FileResult(Status: ToInfo(reader.Stat(path))),
                FileOperation.List => List(reader, path, query, cancellationToken),
                FileOperation.Read => Read(reader, path, query),
                FileOperation.ReadLines => ReadLines(reader, path, query),
                FileOperation.Search => Search(reader, path, query, cancellationToken),
                _ => throw new ArgumentException($"Unsupported operation {query.Operation}."),
            };
            return CheckSize(result);
        }
        catch (FileSystemException ex)
        {
            return FileOutcome.Fail(CodeOf(ex.Code), ex.Message);
        }
        catch (ArgumentException ex)
        {
            return FileOutcome.Fail(ErrorCodes.InvalidRequest, ex.Message);
        }
    }

    /// <summary>
    /// Executes the operations of a batch in order. A failed operation does not stop the others.
    /// </summary>
    private FileOutcome Batch(string source, FileQuery query)
    {
        IReadOnlyList<FileQuery> operations = query.Operations ?? [];

        CheckBatch(query);

        // The root is checked once for the whole batch, so that a batch without write access fails as one request.
        _roots.Get(query.Root, source, RootAccess.Write);
        var entries = new List<FileBatchEntry>(operations.Count);
        foreach (FileQuery operation in operations)
        {
            FileOutcome outcome;
            try
            {
                outcome = Write(source, operation);
            }
            catch (FileSystemException ex)
            {
                outcome = FileOutcome.Fail(CodeOf(ex.Code), ex.Message);
            }
            catch (ArgumentException ex)
            {
                outcome = FileOutcome.Fail(ErrorCodes.InvalidRequest, ex.Message);
            }

            entries.Add(new FileBatchEntry(outcome.Result, outcome.Error, outcome.Detail));
        }

        return new FileOutcome(new FileResult(Results: entries));
    }

    /// <summary>
    /// Throws if <paramref name="query"/> is not a valid batch.
    /// </summary>
    internal static void CheckBatch(FileQuery query)
    {
        IReadOnlyList<FileQuery> operations = query.Operations ?? [];
        if (operations.Count is 0 or > ProtocolConstants.MaxBatchOperations)
        {
            throw new ArgumentException($"A batch must contain 1 to {ProtocolConstants.MaxBatchOperations} operations.");
        }

        foreach (FileQuery operation in operations)
        {
            if (!operation.Operation.IsWrite() || operation.Operation == FileOperation.Batch || operation.Root != query.Root)
            {
                throw new ArgumentException("A batch contains only write operations other than batch, on the root of the batch.");
            }
        }
    }

    /// <summary>
    /// Executes a write operation, which requires write access on the root, see <c>docs/FileTool.md</c> section 11.
    /// </summary>
    private FileOutcome Write(string source, FileQuery query)
    {
        FileRoot root = _roots.Get(query.Root, source, RootAccess.Write);
        RelativePath path = RelativePath.Parse(query.Path);
        var writer = new FileWriter(root, _limits);
        WriteResult? result;
        switch (query.Operation)
        {
            case FileOperation.Write:
                result = writer.Write(path, query.Content ?? throw new ArgumentException("content is required."), query.ExpectedSha256);
                break;
            case FileOperation.Patch:
                result = writer.Patch(path, query.Patch ?? throw new ArgumentException("patch is required."), query.ExpectedSha256);
                break;
            case FileOperation.CreateDirectory:
                writer.CreateDirectory(path, query.Parents);
                result = null;
                break;
            case FileOperation.Move:
                result = writer.Move(path, RelativePath.Parse(query.Destination ?? throw new ArgumentException("destination is required.")));
                break;
            case FileOperation.Delete:
                result = writer.Delete(path, query.ExpectedSha256);
                break;
            default:
                throw new ArgumentException($"Unsupported operation {query.Operation}.");
        }

        return new FileOutcome(result is null
            ? new FileResult(Status: new FileEntryInfo(path.ToString(), FileEntryKind.Directory))
            : new FileResult(Status: new FileEntryInfo(result.Path, FileEntryKind.File), Sha256: result.Sha256After, PreviousSha256: result.Sha256Before));
    }

    private static FileResult List(FileReader reader, RelativePath path, FileQuery query, CancellationToken cancellationToken)
    {
        int depth = query.Depth ?? 1;
        if (depth < 1)
        {
            throw new ArgumentException("depth must be at least 1.");
        }

        DirectoryListing listing = reader.List(path, depth, query.Details, cancellationToken, query.Hashes);
        return new FileResult(Entries: listing.Entries.Select(ToInfo).ToList(), Truncated: listing.Truncated);
    }

    private FileResult Read(FileReader reader, RelativePath path, FileQuery query)
    {
        long offset = query.Offset ?? 0;
        int length = query.Length ?? _limits.ChunkBytes;
        if (offset < 0 || length < 0)
        {
            throw new ArgumentException("offset and length must not be negative.");
        }

        FileChunk chunk = reader.Read(path, offset, length);
        return new FileResult(Data: chunk.Data, Offset: chunk.Offset, Size: chunk.Size, Sha256: chunk.Sha256);
    }

    private static FileResult ReadLines(FileReader reader, RelativePath path, FileQuery query)
    {
        int first = query.FirstLine ?? 1;
        if (first < 1 || query.LastLine < first)
        {
            throw new ArgumentException("first_line must be at least 1, and last_line must not be less than first_line.");
        }

        LineRange range = reader.ReadLines(path, first, query.LastLine);
        return new FileResult(Lines: range.Lines, FirstLine: range.FirstLine, TotalLines: range.TotalLines, Sha256: range.Sha256,
            Truncated: range.Truncated);
    }

    private static FileResult Search(FileReader reader, RelativePath path, FileQuery query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(query.Pattern) || query.Pattern.Length > MaxPatternLength)
        {
            throw new ArgumentException($"pattern must have 1 to {MaxPatternLength} characters.");
        }

        Glob? include = query.Include is null ? null : Glob.Parse(query.Include, ignoreCase: OperatingSystem.IsWindows() || OperatingSystem.IsMacOS());
        SearchResult result = reader.Search(path, new SearchQuery(query.Pattern, query.Literal, query.IgnoreCase, include), cancellationToken);
        return new FileResult(
            Matches: result.Matches.Select(m => new FileMatch(m.Path, m.Line, m.Text)).ToList(),
            FilesSearched: result.FilesSearched,
            FilesSkipped: result.FilesSkipped,
            Truncated: result.Truncated);
    }

    /// <summary>
    /// Rejects a result whose frame would exceed <see cref="ProtocolConstants.MaxFrameBytes"/>.
    /// </summary>
    /// <remarks>
    /// The limits of the file system bound the raw content, but JSON escaping can enlarge text up to
    /// six times, for example for control characters.
    /// </remarks>
    private static FileOutcome CheckSize(FileResult result)
    {
        int size = JsonSerializer.SerializeToUtf8Bytes(result, ProtocolJsonContext.Default.FileResult).Length;
        if (size > ProtocolConstants.MaxFrameBytes - FrameOverheadBytes)
        {
            return FileOutcome.Fail(ErrorCodes.TooLarge, $"The result is {size} bytes in JSON, which exceeds the frame limit. Request a smaller range.");
        }

        return new FileOutcome(result);
    }

    private static FileEntryInfo ToInfo(FileStatus status) =>
        new(status.Path, ToKind(status.Kind), status.Size, status.ModifiedAt, status.Sha256);

    private static FileEntryInfo ToInfo(DirectoryEntry entry) =>
        new(entry.Path, ToKind(entry.Kind), entry.Size, entry.ModifiedAt, entry.Sha256);

    private static FileEntryKind ToKind(FileKind kind) => kind switch
    {
        FileKind.File => FileEntryKind.File,
        FileKind.Directory => FileEntryKind.Directory,
        FileKind.SymbolicLink => FileEntryKind.SymbolicLink,
        _ => FileEntryKind.Other,
    };

    /// <summary>
    /// Returns the protocol error code of <paramref name="code"/>.
    /// </summary>
    internal static string CodeOf(FileSystemErrorCode code) => code switch
    {
        FileSystemErrorCode.InvalidPath => ErrorCodes.InvalidPath,
        FileSystemErrorCode.UnknownRoot => ErrorCodes.UnknownRoot,
        FileSystemErrorCode.RootUnavailable => ErrorCodes.RootUnavailable,
        FileSystemErrorCode.NotFound => ErrorCodes.NotFound,
        FileSystemErrorCode.SymbolicLink => ErrorCodes.SymbolicLink,
        FileSystemErrorCode.NotAFile => ErrorCodes.NotAFile,
        FileSystemErrorCode.NotADirectory => ErrorCodes.NotADirectory,
        FileSystemErrorCode.TooLarge => ErrorCodes.TooLarge,
        FileSystemErrorCode.AccessDenied => ErrorCodes.AccessDenied,
        FileSystemErrorCode.Unsupported => ErrorCodes.Unsupported,
        FileSystemErrorCode.AlreadyExists => ErrorCodes.AlreadyExists,
        FileSystemErrorCode.Conflict => ErrorCodes.Conflict,
        FileSystemErrorCode.Denied => ErrorCodes.Denied,
        FileSystemErrorCode.PatchFailed => ErrorCodes.PatchFailed,
        _ => ErrorCodes.IOError,
    };

    private static string OperationName(FileOperation operation) =>
        JsonSerializer.Serialize(operation, ProtocolJsonContext.Default.FileOperation).Trim('"');

    /// <summary>
    /// Bounds a value taken from a request before it is written to the audit log.
    /// </summary>
    private static string Truncate(string? value) => value is null ? "" : value.Length > 4_096 ? value[..4_096] : value;
}
