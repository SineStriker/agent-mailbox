namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The effect that a write operation would have, determined without changing any file.
/// </summary>
/// <param name="Before">The current content of the file, or <see langword="null"/> if it does not exist.</param>
/// <param name="Sha256Before">The SHA-256 of <paramref name="Before"/>, or <see langword="null"/> if the file does not exist.</param>
/// <param name="After">The content after the operation, or <see langword="null"/> if the file would be deleted.</param>
public sealed record WritePlan(byte[]? Before, string? Sha256Before, byte[]? After);
