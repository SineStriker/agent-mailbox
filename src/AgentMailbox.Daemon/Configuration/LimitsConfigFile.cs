using Tomlyn.Serialization;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The TOML representation of the <c>[limits]</c> table, see <c>docs/Design.md</c> section 11.2.
/// </summary>
internal sealed class LimitsConfigFile
{
    /// <summary>
    /// The largest file that an operation reads.
    /// </summary>
    [TomlPropertyName("max_file_bytes")]
    public long? MaxFileBytes { get; set; }

    /// <summary>
    /// The largest number of file requests that one machine may make per minute.
    /// </summary>
    [TomlPropertyName("max_req_per_min")]
    public long? MaxRequestsPerMinute { get; set; }
}
