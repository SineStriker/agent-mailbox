namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// An entry of a directory listing.
/// </summary>
/// <param name="Path">The path relative to the root.</param>
/// <param name="Kind">The type of the entry.</param>
/// <param name="Size">The size in bytes of a regular file, if requested, otherwise <see langword="null"/>.</param>
/// <param name="ModifiedAt">The last modification time of a file or directory, if requested, otherwise <see langword="null"/>.</param>
/// <param name="Sha256">The SHA-256 of a regular file, if requested and within the hashing budget, otherwise <see langword="null"/>.</param>
public sealed record DirectoryEntry(string Path, FileKind Kind, long? Size, DateTimeOffset? ModifiedAt, string? Sha256 = null);
