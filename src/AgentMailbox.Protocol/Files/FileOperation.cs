using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Files;

/// <summary>
/// Specifies a file operation. The read operations are described in <c>docs/FileTool.md</c> section 6, the write operations in section 11.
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

    /// <summary>
    /// Replaces or creates a regular file, see <c>docs/FileTool.md</c> section 11.1.
    /// </summary>
    [JsonStringEnumMemberName("write")]
    Write,

    /// <summary>
    /// Applies a unified diff to a regular text file.
    /// </summary>
    [JsonStringEnumMemberName("patch")]
    Patch,

    /// <summary>
    /// Creates a directory.
    /// </summary>
    [JsonStringEnumMemberName("mkdir")]
    CreateDirectory,

    /// <summary>
    /// Renames a regular file within its root.
    /// </summary>
    [JsonStringEnumMemberName("move")]
    Move,

    /// <summary>
    /// Deletes a regular file.
    /// </summary>
    [JsonStringEnumMemberName("delete")]
    Delete,

    /// <summary>
    /// Executes several write operations on one root in order. Each operation succeeds or fails
    /// independently, and the batch is not a transaction.
    /// </summary>
    [JsonStringEnumMemberName("batch")]
    Batch,
}

/// <summary>
/// Classifies file operations.
/// </summary>
public static class FileOperationExtensions
{
    /// <summary>
    /// Returns whether <paramref name="operation"/> modifies files, which requires write access and
    /// is subject to the review policies with the operation <c>fs_write</c>.
    /// </summary>
    public static bool IsWrite(this FileOperation operation) =>
        operation is FileOperation.Write or FileOperation.Patch or FileOperation.CreateDirectory or FileOperation.Move or FileOperation.Delete
            or FileOperation.Batch;
}
