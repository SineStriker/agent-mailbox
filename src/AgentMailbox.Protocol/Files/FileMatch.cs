namespace AgentMailbox.Protocol.Files;

/// <summary>
/// A line that matches a search.
/// </summary>
/// <param name="Path">The path of the file relative to the root.</param>
/// <param name="Line">The one-based line number.</param>
/// <param name="Text">The line without its terminator, possibly cut.</param>
public sealed record FileMatch(string Path, int Line, string Text);
