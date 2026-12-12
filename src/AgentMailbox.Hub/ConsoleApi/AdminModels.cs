using System.Text;

using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Agents;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.ConsoleApi;

// The request and response bodies of the message and administration API, see docs/Review.md section 8.1.
// ToString of every request with a password omits the password.

/// <summary>
/// The body of an administration action that requires only the password of the current user.
/// </summary>
internal sealed record ConfirmRequest(string Password)
{
    private bool PrintMembers(StringBuilder builder) => false;
}

/// <summary>
/// The body of <c>POST /api/password</c>.
/// </summary>
internal sealed record ChangePasswordRequest(string Password, string NewPassword)
{
    private bool PrintMembers(StringBuilder builder) => false;
}

/// <summary>
/// The body of <c>POST /api/admin/users</c>.
/// </summary>
internal sealed record NewUserRequest(string Name, string NewPassword, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Name = {Name}");
        return true;
    }
}

/// <summary>
/// The body of <c>POST /api/admin/users/{name}/password</c>.
/// </summary>
internal sealed record ResetPasswordRequest(string NewPassword, string Password)
{
    private bool PrintMembers(StringBuilder builder) => false;
}

/// <summary>
/// The body of <c>PUT /api/admin/users/{name}</c>.
/// </summary>
internal sealed record UserProfileRequest(string DisplayName, string Group, string Note, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"DisplayName = {DisplayName}, Group = {Group}");
        return true;
    }
}

/// <summary>
/// The body of <c>POST /api/admin/users/{name}/role</c>.
/// </summary>
internal sealed record RoleRequest(string Role, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Role = {Role}");
        return true;
    }
}

/// <summary>
/// The body of <c>POST /api/admin/users/{name}/enabled</c>.
/// </summary>
internal sealed record EnabledRequest(bool Enabled, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Enabled = {Enabled}");
        return true;
    }
}

/// <summary>
/// The body of <c>PUT /api/profile</c> and its answer.
/// </summary>
internal sealed record DisplayNameRequest(string DisplayName);

/// <summary>
/// The body of <c>POST /api/admin/machines</c>.
/// </summary>
/// <param name="Id">The machine identifier.</param>
/// <param name="Password">The password of the current user.</param>
/// <param name="SshKey">The OpenSSH public key of the machine for the SSH transport, or <see langword="null"/> for a token.</param>
internal sealed record NewMachineRequest(string Id, string Password, string? SshKey = null)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Id = {Id}");
        return true;
    }
}

/// <summary>
/// The body of <c>POST /api/admin/machines/{id}/owners</c>.
/// </summary>
internal sealed record AddOwnerRequest(string User, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"User = {User}");
        return true;
    }
}

/// <summary>
/// The credential of a machine, returned once: a token, or the line of <c>authorized_keys</c> for the SSH transport.
/// </summary>
internal sealed record MachineCredential(string? Token = null, string? AuthorizedKey = null);

/// <summary>
/// A user in <c>GET /api/admin/users</c>, see <see cref="Storage.StoredUser"/>.
/// </summary>
internal sealed record UserEntry(
    string Name, string Role, DateTimeOffset CreatedAt, IReadOnlyList<string> Machines, string DisplayName, string Group, string Note, bool Enabled);

/// <summary>
/// A machine in <c>GET /api/admin/machines</c>.
/// </summary>
/// <param name="Id">The machine identifier.</param>
/// <param name="Online">Whether the machine is connected.</param>
/// <param name="CreatedAt">The time of registration.</param>
/// <param name="Owners">The owners of the machine.</param>
/// <param name="PendingReviews">The pending review items of the machine.</param>
/// <param name="Ssh">The state of the relay line of the machine in <c>authorized_keys</c>, see <c>docs/Design.md</c> section 10, or <see langword="null"/> for a machine registered with a token.</param>
internal sealed record AdminMachineEntry(string Id, bool Online, DateTimeOffset CreatedAt, IReadOnlyList<string> Owners, int PendingReviews, string? Ssh = null);

/// <summary>
/// A message in <c>GET /api/messages</c> and <c>GET /api/messages/{id}</c>. The list omits the body and the references.
/// </summary>
internal sealed record MessageEntry(
    string Id,
    string Thread,
    string? InReplyTo,
    string From,
    IReadOnlyList<string> To,
    IReadOnlyList<string> Cc,
    MessageKind Kind,
    string Subject,
    DateTimeOffset CreatedAt,
    DateTimeOffset SubmittedAt,
    IReadOnlyList<RecipientEntry> Recipients,
    string? Body = null,
    IReadOnlyList<FileReference>? Refs = null);

/// <summary>
/// A conversation in <c>GET /api/threads</c>, see <c>docs/Review.md</c> section 8.5.
/// </summary>
/// <param name="Thread">The thread identifier.</param>
/// <param name="Subject">The subject of the oldest visible message.</param>
/// <param name="Starter">The address of the starter, or <see langword="null"/> if it was not recorded.</param>
/// <param name="Messages">The number of visible messages.</param>
/// <param name="LastFrom">The sender of the newest visible message.</param>
/// <param name="LastAppearance">The appearance of <paramref name="LastFrom"/>.</param>
/// <param name="LastSubmittedAt">The submission time of the newest visible message.</param>
/// <param name="LastPreview">The beginning of the body of the newest visible message.</param>
internal sealed record ThreadEntry(
    string Thread,
    string Subject,
    string? Starter,
    int Messages,
    string LastFrom,
    AgentAppearance LastAppearance,
    DateTimeOffset LastSubmittedAt,
    string LastPreview);

/// <summary>
/// A page of <c>GET /api/threads</c>.
/// </summary>
/// <param name="Items">The conversations of the page, the one with the newest visible message first.</param>
/// <param name="Total">The number of conversations that match the filters.</param>
internal sealed record ThreadPage(IReadOnlyList<ThreadEntry> Items, int Total);

/// <summary>
/// A conversation in <c>GET /api/threads/{id}</c>, see <c>docs/Review.md</c> section 8.5.
/// </summary>
/// <param name="Thread">The thread identifier.</param>
/// <param name="Subject">The subject of the oldest visible message.</param>
/// <param name="Starter">The address of the starter, or <see langword="null"/> if it was not recorded.</param>
/// <param name="Appearances">The appearance of each sender of <paramref name="Messages"/>, <paramref name="Previous"/> and <paramref name="Originals"/>.</param>
/// <param name="Messages">The visible messages of the page with their bodies, oldest first.</param>
/// <param name="Offset">The position of the first message of the page among the visible messages.</param>
/// <param name="Total">The number of visible messages.</param>
/// <param name="Previous">The visible message before the page, used for grouping and quotes only, or <see langword="null"/>.</param>
/// <param name="Originals">The visible messages that a message of the page replies to and that are not on the page.</param>
/// <param name="Hidden">The number of messages of the conversation that the user cannot see.</param>
internal sealed record ThreadView(
    string Thread,
    string Subject,
    string? Starter,
    IReadOnlyDictionary<string, AgentAppearance> Appearances,
    IReadOnlyList<MessageEntry> Messages,
    int Offset,
    int Total,
    MessageEntry? Previous,
    IReadOnlyList<MessageEntry> Originals,
    int Hidden);

/// <summary>
/// An agent in <c>GET /api/agents</c>, see <c>docs/Review.md</c> section 8.5.
/// </summary>
/// <param name="Address">The address of the agent.</param>
/// <param name="Machine">The machine of the agent.</param>
/// <param name="Online">Whether the machine is connected to the hub.</param>
/// <param name="Appearance">The appearance of the agent.</param>
/// <param name="Profile">The profile that the daemon reported, or <see langword="null"/> if the agent has none.</param>
/// <param name="LastActive">The latest time at which the agent sent a message or marked one read, or <see langword="null"/>.</param>
internal sealed record AgentEntry(string Address, string Machine, bool Online, AgentAppearance Appearance, ReportedAgent? Profile, DateTimeOffset? LastActive);

/// <summary>
/// The body of <c>PUT /api/agents/{address}</c>.
/// </summary>
internal sealed record AppearanceRequest(string? DisplayName, int Color, string? Icon);

/// <summary>
/// The delivery status of one recipient of a message.
/// </summary>
internal sealed record RecipientEntry(string Address, string Status, DateTimeOffset UpdatedAt);

/// <summary>
/// A record in <c>GET /api/admin/audit</c>.
/// </summary>
internal sealed record AuditEntry(
    long Id,
    DateTimeOffset At,
    string Source,
    string Agent,
    string Target,
    string Root,
    string Operation,
    string Path,
    string Result,
    string? Sha256,
    string? PreviousSha256,
    string? Destination,
    string? WriteId);

/// <summary>
/// A page of <c>GET /api/messages</c>.
/// </summary>
/// <param name="Items">The messages of the page, newest first, without bodies.</param>
/// <param name="Total">The number of messages that match the filters.</param>
internal sealed record MessagePage(IReadOnlyList<MessageEntry> Items, int Total);

/// <summary>
/// A page of <c>GET /api/admin/audit</c>.
/// </summary>
/// <param name="Items">The records of the page, newest first.</param>
/// <param name="Total">The number of records that match the filters.</param>
internal sealed record AuditPage(IReadOnlyList<AuditEntry> Items, int Total);
