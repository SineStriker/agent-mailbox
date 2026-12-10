namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The result of a directory listing.
/// </summary>
/// <param name="Entries">The entries, ordered by path with ordinal comparison.</param>
/// <param name="Truncated">Whether the listing stopped at <see cref="FileLimits.MaxEntries"/>.</param>
public sealed record DirectoryListing(IReadOnlyList<DirectoryEntry> Entries, bool Truncated);
