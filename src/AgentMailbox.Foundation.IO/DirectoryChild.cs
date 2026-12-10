namespace AgentMailbox.Foundation.IO;

/// <summary>
/// An entry of a directory listing.
/// </summary>
/// <param name="Name">The name of the entry.</param>
/// <param name="Kind">The type of the entry, determined without following symbolic links.</param>
public sealed record DirectoryChild(string Name, EntryKind Kind);
