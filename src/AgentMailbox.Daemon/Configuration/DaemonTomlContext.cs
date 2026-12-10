using Tomlyn.Serialization;

namespace AgentMailbox.Daemon.Configuration;

/// <summary>
/// The source-generated TOML context of the daemon configuration.
/// </summary>
[TomlSerializable(typeof(DaemonConfigFile))]
[TomlSerializable(typeof(RootConfigFile))]
[TomlSerializable(typeof(LimitsConfigFile))]
internal sealed partial class DaemonTomlContext : TomlSerializerContext;
