namespace AgentMailbox.FileSystem.Native;

/// <summary>
/// A directory entry as reported by the operating system, without following symbolic links.
/// </summary>
/// <param name="Name">The name of the entry.</param>
/// <param name="Kind">The type of the entry.</param>
internal sealed record NativeEntry(string Name, FileKind Kind);
