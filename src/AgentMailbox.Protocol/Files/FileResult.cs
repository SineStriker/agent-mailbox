namespace AgentMailbox.Protocol.Files;

/// <summary>
/// The result of a file operation. Each operation sets only its own properties.
/// </summary>
/// <param name="Status">For <see cref="FileOperation.Stat"/>: the metadata.</param>
/// <param name="Entries">For <see cref="FileOperation.List"/>: the entries ordered by path.</param>
/// <param name="Data">For <see cref="FileOperation.Read"/>: the bytes read, encoded as Base64 in JSON.</param>
/// <param name="Offset">For <see cref="FileOperation.Read"/>: the offset of the first byte read.</param>
/// <param name="Size">For <see cref="FileOperation.Read"/>: the size of the whole file.</param>
/// <param name="Sha256">For <see cref="FileOperation.Read"/> and <see cref="FileOperation.ReadLines"/>: the SHA-256 of the whole file. For a write operation on a file: the SHA-256 after the operation, or <see langword="null"/> after a deletion.</param>
/// <param name="Lines">For <see cref="FileOperation.ReadLines"/>: the lines without terminators.</param>
/// <param name="FirstLine">For <see cref="FileOperation.ReadLines"/>: the one-based number of the first line returned.</param>
/// <param name="TotalLines">For <see cref="FileOperation.ReadLines"/>: the number of lines in the file.</param>
/// <param name="Matches">For <see cref="FileOperation.Search"/>: the matching lines.</param>
/// <param name="FilesSearched">For <see cref="FileOperation.Search"/>: the number of files read.</param>
/// <param name="FilesSkipped">For <see cref="FileOperation.Search"/>: the number of binary, large or inaccessible files.</param>
/// <param name="Truncated">Whether a listing, a line range or a search stopped at a limit.</param>
/// <param name="Preview">For a write operation with <see cref="FileQuery.Preview"/>: the description of its effect for the reviewer, usually a unified diff.</param>
/// <param name="PendingReview">For a write operation held for review: the identifier of the held write. Its outcome arrives later as a message from <c>review@hub</c>.</param>
/// <param name="Results">For <see cref="FileOperation.Batch"/>: the outcome of each operation, in the order of the request.</param>
/// <param name="PreviousSha256">For a write operation on a file: the SHA-256 before the operation, or <see langword="null"/> if the file did not exist.</param>
public sealed record FileResult(
    FileEntryInfo? Status = null,
    IReadOnlyList<FileEntryInfo>? Entries = null,
    byte[]? Data = null,
    long? Offset = null,
    long? Size = null,
    string? Sha256 = null,
    IReadOnlyList<string>? Lines = null,
    int? FirstLine = null,
    int? TotalLines = null,
    IReadOnlyList<FileMatch>? Matches = null,
    int? FilesSearched = null,
    int? FilesSkipped = null,
    bool Truncated = false,
    string? PreviousSha256 = null,
    IReadOnlyList<FileBatchEntry>? Results = null,
    string? Preview = null,
    string? PendingReview = null);
