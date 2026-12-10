using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Files;

/// <summary>
/// Specifies the type of a directory entry.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FileEntryKind>))]
public enum FileEntryKind
{
    /// <summary>
    /// A regular file.
    /// </summary>
    [JsonStringEnumMemberName("file")]
    File,

    /// <summary>
    /// A directory.
    /// </summary>
    [JsonStringEnumMemberName("directory")]
    Directory,

    /// <summary>
    /// A symbolic link or another reparse point, which file operations do not follow.
    /// </summary>
    [JsonStringEnumMemberName("symlink")]
    SymbolicLink,

    /// <summary>
    /// A device, a named pipe, a socket, or an entry of unknown type.
    /// </summary>
    [JsonStringEnumMemberName("other")]
    Other,
}
