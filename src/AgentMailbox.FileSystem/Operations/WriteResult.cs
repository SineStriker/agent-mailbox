namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The outcome of a write operation on a regular file.
/// </summary>
/// <param name="Path">The path relative to the root.</param>
/// <param name="Sha256Before">The SHA-256 of the file before the operation, or <see langword="null"/> if it did not exist or exceeds the hashing limit.</param>
/// <param name="Sha256After">The SHA-256 of the file after the operation, or <see langword="null"/> if the file was deleted or exceeds the hashing limit.</param>
public sealed record WriteResult(string Path, string? Sha256Before, string? Sha256After);
