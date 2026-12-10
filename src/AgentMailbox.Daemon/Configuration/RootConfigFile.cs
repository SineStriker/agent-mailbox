using Tomlyn.Serialization;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The TOML representation of a <c>[[root]]</c> table, see <c>docs/Design.md</c> section 11.2.
/// </summary>
internal sealed class RootConfigFile
{
    /// <summary>
    /// The name of the root.
    /// </summary>
    [TomlPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>
    /// The directory of the root.
    /// </summary>
    [TomlPropertyName("path")]
    public string? Path { get; set; }

    /// <summary>
    /// The machines allowed to read, or <c>*</c>. Default: none.
    /// </summary>
    [TomlPropertyName("read")]
    public List<string>? Read { get; set; }

    /// <summary>
    /// The machines allowed to write, or <c>*</c>. Default: none.
    /// </summary>
    [TomlPropertyName("write")]
    public List<string>? Write { get; set; }

    /// <summary>
    /// Glob patterns appended to the default deny list.
    /// </summary>
    [TomlPropertyName("deny_extra")]
    public List<string>? DenyExtra { get; set; }

    /// <summary>
    /// Whether machines with write access may delete regular files. Default: <see langword="false"/>.
    /// </summary>
    [TomlPropertyName("allow_rm")]
    public bool? AllowRemove { get; set; }
}
