using System.Text.Json.Serialization;

using AgentMailbox.Hub.Storage;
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
[JsonSerializable(typeof(IReadOnlyList<SessionEntry>))]
[JsonSerializable(typeof(ApiError))]
[JsonSerializable(typeof(RejectRequest))]
[JsonSerializable(typeof(IReadOnlyList<MachineInfo>))]
[JsonSerializable(typeof(IReadOnlyList<ReviewEntry>))]
[JsonSerializable(typeof(ConfirmRequest))]
[JsonSerializable(typeof(MachineDetails))]
[JsonSerializable(typeof(ViewersRequest))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(ChangePasswordRequest))]
[JsonSerializable(typeof(NewUserRequest))]
[JsonSerializable(typeof(ResetPasswordRequest))]
[JsonSerializable(typeof(UserProfileRequest))]
[JsonSerializable(typeof(DataSummary))]
[JsonSerializable(typeof(CleanupCounts))]
[JsonSerializable(typeof(CleanupRequest))]
[JsonSerializable(typeof(RetentionRequest))]
[JsonSerializable(typeof(RoleRequest))]
[JsonSerializable(typeof(EnabledRequest))]
[JsonSerializable(typeof(DisplayNameRequest))]
[JsonSerializable(typeof(UserEntry))]
[JsonSerializable(typeof(NewMachineRequest))]
[JsonSerializable(typeof(AddOwnerRequest))]
[JsonSerializable(typeof(MachineCredential))]
[JsonSerializable(typeof(IReadOnlyList<UserEntry>))]
[JsonSerializable(typeof(IReadOnlyList<AdminMachineEntry>))]
[JsonSerializable(typeof(MessageEntry))]
[JsonSerializable(typeof(MessagePage))]
[JsonSerializable(typeof(ThreadPage))]
[JsonSerializable(typeof(ThreadView))]
[JsonSerializable(typeof(IReadOnlyList<AgentEntry>))]
[JsonSerializable(typeof(AppearanceRequest))]
[JsonSerializable(typeof(AgentAppearance))]
[JsonSerializable(typeof(AuditPage))]
[JsonSerializable(typeof(RegisterRequest))]
[JsonSerializable(typeof(RegistrationStatus))]
[JsonSerializable(typeof(RegisterResult))]
[JsonSerializable(typeof(HubSettings))]
[JsonSerializable(typeof(SettingsRequest))]
internal sealed partial class ConsoleJsonContext : JsonSerializerContext;
