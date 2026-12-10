namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// A byte range of a regular file.
/// </summary>
/// <param name="Data">The bytes read, at most <see cref="FileLimits.ChunkBytes"/>.</param>
/// <param name="Offset">The offset of the first byte read.</param>
/// <param name="Size">The size of the whole file.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of the whole file.</param>
public sealed record FileChunk(byte[] Data, long Offset, long Size, string Sha256);
