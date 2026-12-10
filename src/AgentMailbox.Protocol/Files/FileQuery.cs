namespace AgentMailbox.Protocol.Files;

/// <summary>
/// A file operation on one root of the target machine.
/// </summary>
/// <remarks>
/// Each operation reads only its own parameters and ignores the others.
/// </remarks>
/// <param name="Root">The name of the root.</param>
/// <param name="Path">The path relative to the root, with components separated by <c>/</c>.</param>
/// <param name="Operation">The operation.</param>
/// <param name="Depth">For <see cref="FileOperation.List"/>: the number of levels. Default: 1.</param>
/// <param name="Details">For <see cref="FileOperation.List"/>: whether to report sizes and modification times.</param>
/// <param name="Offset">For <see cref="FileOperation.Read"/>: the offset of the first byte. Default: 0.</param>
/// <param name="Length">For <see cref="FileOperation.Read"/>: the number of bytes. Default and maximum: the chunk size of the target machine.</param>
/// <param name="FirstLine">For <see cref="FileOperation.ReadLines"/>: the one-based first line. Default: 1.</param>
/// <param name="LastLine">For <see cref="FileOperation.ReadLines"/>: the one-based last line, inclusive. Default: the end of the file.</param>
/// <param name="Pattern">For <see cref="FileOperation.Search"/>: the regular expression or literal string.</param>
/// <param name="Literal">For <see cref="FileOperation.Search"/>: whether <paramref name="Pattern"/> is literal.</param>
/// <param name="IgnoreCase">For <see cref="FileOperation.Search"/>: whether letters match regardless of case.</param>
/// <param name="Include">For <see cref="FileOperation.Search"/>: the glob that file paths must match.</param>
/// <param name="Content">For <see cref="FileOperation.Write"/>: the new content, encoded as Base64 in JSON.</param>
/// <param name="Patch">For <see cref="FileOperation.Patch"/>: the unified diff of the file.</param>
/// <param name="ExpectedSha256">For <see cref="FileOperation.Write"/>: the SHA-256 that the current content must have, or <see langword="null"/> if the file must not exist. For <see cref="FileOperation.Patch"/> and <see cref="FileOperation.Delete"/>: the SHA-256 to check, or <see langword="null"/> to skip the check.</param>
/// <param name="Destination">For <see cref="FileOperation.Move"/>: the new path in the same root.</param>
/// <param name="Parents">For <see cref="FileOperation.CreateDirectory"/>: whether missing parents are created and an existing directory is accepted.</param>
/// <param name="Hashes">For <see cref="FileOperation.List"/>: whether to report the SHA-256 of each regular file, which implies <paramref name="Details"/>.</param>
/// <param name="Preview">For a write operation: whether the target machine only checks the operation and describes its effect, without changing any file. Only the hub sends previews.</param>
/// <param name="Operations">For <see cref="FileOperation.Batch"/>: the write operations, executed in order on the same root. Each must name the root of the batch.</param>
public sealed record FileQuery(
    string Root,
    string Path,
    FileOperation Operation,
    int? Depth = null,
    bool Details = false,
    long? Offset = null,
    int? Length = null,
    int? FirstLine = null,
    int? LastLine = null,
    string? Pattern = null,
    bool Literal = false,
    bool IgnoreCase = false,
    string? Include = null,
    byte[]? Content = null,
    string? Patch = null,
    string? ExpectedSha256 = null,
    string? Destination = null,
    bool Parents = false,
    bool Hashes = false,
    IReadOnlyList<FileQuery>? Operations = null,
    bool Preview = false);
