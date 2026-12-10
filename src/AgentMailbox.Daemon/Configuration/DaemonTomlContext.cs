using Tomlyn.Serialization;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The source-generated TOML context of the daemon configuration, required under Native AOT.
/// </summary>
[TomlSerializable(typeof(DaemonConfigFile))]
internal sealed partial class DaemonTomlContext : TomlSerializerContext;
