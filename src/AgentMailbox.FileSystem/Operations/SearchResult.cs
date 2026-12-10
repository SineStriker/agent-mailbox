namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The result of a search.
/// </summary>
/// <param name="Matches">The matching lines, ordered by path and line number.</param>
/// <param name="FilesSearched">The number of files read.</param>
/// <param name="FilesSkipped">The number of files not read because they are binary, too large, or not accessible.</param>
/// <param name="Truncated">Whether the search stopped at <see cref="FileLimits.MaxMatches"/> or <see cref="FileLimits.MaxSearchBytes"/>.</param>
public sealed record SearchResult(IReadOnlyList<SearchMatch> Matches, int FilesSearched, int FilesSkipped, bool Truncated);
