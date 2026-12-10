using System.Text.Json.Serialization;

namespace AgentMailbox.Daemon.Storage;

/// <summary>
/// Serializes the arguments of wake commands in the daemon database.
/// </summary>
[JsonSerializable(typeof(string[]))]
internal sealed partial class WakeJsonContext : JsonSerializerContext;
