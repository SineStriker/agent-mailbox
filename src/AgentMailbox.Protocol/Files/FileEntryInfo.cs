namespace AgentMailbox.Protocol.Files;

/// <summary>
/// The metadata of a path or a directory entry.
/// </summary>
/// <param name="Path">The path relative to the root.</param>
/// <param name="Kind">The type of the entry.</param>
/// <param name="Size">The size in bytes of a regular file, if known.</param>
/// <param name="ModifiedAt">The last modification time, if known.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of a regular file, if computed.</param>
public sealed record FileEntryInfo(
    string Path,
    FileEntryKind Kind,
    long? Size = null,
    DateTimeOffset? ModifiedAt = null,
    string? Sha256 = null);
