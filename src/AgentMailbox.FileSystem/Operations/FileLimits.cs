namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The size limits of file operations, see <c>docs/Design.md</c> section 6.2, item 4.
/// </summary>
/// <param name="MaxFileBytes">The largest file that an operation reads, hashes or searches.</param>
/// <param name="ChunkBytes">The largest amount of file content returned by one request.</param>
/// <param name="MaxEntries">The largest number of entries returned by one listing.</param>
/// <param name="MaxMatches">The largest number of matches returned by one search.</param>
/// <param name="MaxSearchBytes">The largest total size of the files read by one search.</param>
/// <param name="MaxLineChars">The length at which a line in a search result is cut.</param>
/// <param name="MaxWriteBytes">The largest content of one write, and the largest patch.</param>
public sealed record FileLimits(
    long MaxFileBytes = 20_000_000,
    int ChunkBytes = 1 << 20,
    int MaxEntries = 10_000,
    int MaxMatches = 1_000,
    long MaxSearchBytes = 256_000_000,
    int MaxLineChars = 1_000,
    int MaxWriteBytes = 2 << 20)
{
    /// <summary>
    /// The default limits.
    /// </summary>
    public static FileLimits Default { get; } = new();
}
