namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The metadata of a path.
/// </summary>
/// <param name="Path">The path relative to the root.</param>
/// <param name="Kind">The type of the entry.</param>
/// <param name="Size">The size in bytes of a regular file, otherwise <see langword="null"/>.</param>
/// <param name="ModifiedAt">The last modification time of a file or directory, otherwise <see langword="null"/>.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of a regular file within the size limit, otherwise <see langword="null"/>.</param>
public sealed record FileStatus(string Path, FileKind Kind, long? Size, DateTimeOffset? ModifiedAt, string? Sha256);
