using AgentMailbox.FileSystem.Paths;

namespace AgentMailbox.FileSystem.Operations;

/// <summary>
/// The parameters of a search.
/// </summary>
/// <param name="Pattern">A regular expression in .NET syntax, or a literal string if <paramref name="Literal"/> is <see langword="true"/>.</param>
/// <param name="Literal">Whether <paramref name="Pattern"/> is matched literally.</param>
/// <param name="IgnoreCase">Whether letters match regardless of case.</param>
/// <param name="Include">The glob that file paths must match, or <see langword="null"/> for every file.</param>
public sealed record SearchQuery(string Pattern, bool Literal = false, bool IgnoreCase = false, Glob? Include = null);
