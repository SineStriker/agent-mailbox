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
/// context so that the naming and null-handling options are defined in one place.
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
[JsonSerializable(typeof(Files.FileResult))]
[JsonSerializable(typeof(Files.FileQuery))]
[JsonSerializable(typeof(Files.FileOperation))]
[JsonSerializable(typeof(Transport.StreamPreamble))]
[JsonSerializable(typeof(Transport.RelayHeader))]
public sealed partial class ProtocolJsonContext : JsonSerializerContext;
