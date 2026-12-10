using System.Text.Json.Serialization;

using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The source-generated JSON context of the console API.
/// </summary>
/// <remarks>
/// The options match <see cref="Protocol.Serialization.ProtocolJsonContext"/>, therefore review entries
/// have the same form in the console API and in the hub protocol.
/// </remarks>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(LoginRequest))]
[JsonSerializable(typeof(SessionInfo))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(ApproveRequest))]
[JsonSerializable(typeof(RejectRequest))]
[JsonSerializable(typeof(IReadOnlyList<MachineInfo>))]
[JsonSerializable(typeof(IReadOnlyList<ReviewEntry>))]
internal sealed partial class ConsoleJsonContext : JsonSerializerContext;
