using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Files;

/// <summary>
/// Specifies a read-only file operation, see <c>docs/FileTool.md</c> section 6.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<FileOperation>))]
public enum FileOperation
{
    /// <summary>
    /// Returns the metadata of a path.
    /// </summary>
    [JsonStringEnumMemberName("stat")]
    Stat,

    /// <summary>
    /// Lists a directory to a given depth. A depth of 1 corresponds to <c>ls</c>, a larger depth to <c>tree</c>.
    /// </summary>
    [JsonStringEnumMemberName("list")]
    List,

    /// <summary>
    /// Reads a byte range of a file.
    /// </summary>
    [JsonStringEnumMemberName("read")]
    Read,

    /// <summary>
    /// Reads a line range of a text file.
    /// </summary>
    [JsonStringEnumMemberName("read_lines")]
    ReadLines,

    /// <summary>
    /// Searches a file or directory for matching lines.
    /// </summary>
    [JsonStringEnumMemberName("search")]
    Search,
}
