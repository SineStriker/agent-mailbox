using System.Text.Json.Serialization;

using AgentMailbox.Protocol.Frames;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Protocol.Serialization;

/// <summary>
/// The source-generated JSON context for all protocol types.
/// </summary>
/// <remarks>
/// Property names use <c>snake_case</c>. Every serialization of a protocol type goes through this
/// context because reflection-based serialization is unavailable under Native AOT.
/// Null values are omitted, therefore every nullable constructor parameter of a protocol type must
/// declare the default value <see langword="null"/>. A nullable parameter without a default is
/// required on input and fails to read its own output.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(Frame))]
[JsonSerializable(typeof(LocalRequest))]
[JsonSerializable(typeof(LocalResponse))]
[JsonSerializable(typeof(MailMessage))]
public sealed partial class ProtocolJsonContext : JsonSerializerContext;
