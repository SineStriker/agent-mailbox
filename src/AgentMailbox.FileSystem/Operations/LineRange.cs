namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// A range of lines of a text file.
/// </summary>
/// <param name="Lines">The lines without their line terminators.</param>
/// <param name="FirstLine">The one-based number of the first line returned.</param>
/// <param name="TotalLines">The number of lines in the file.</param>
/// <param name="Sha256">The lowercase hexadecimal SHA-256 of the whole file.</param>
/// <param name="Truncated">Whether the range stopped early because the returned text reached <see cref="FileLimits.ChunkBytes"/>.</param>
public sealed record LineRange(IReadOnlyList<string> Lines, int FirstLine, int TotalLines, string Sha256, bool Truncated);
