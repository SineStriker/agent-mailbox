using System.Text;

namespace AgentMailbox.Hub.ConsoleApi;

// The request and response bodies of registration and of the hub settings, see docs/Review.md section 8.1.
// ToString of every request with a password omits the password.

/// <summary>
/// The body of <c>POST /api/register</c>.
/// </summary>
internal sealed record RegisterRequest(string Name, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Name = {Name}");
        return true;
    }
}

/// <summary>
/// The response of <c>GET /api/register</c>.
/// </summary>
/// <param name="Open">Whether registration is possible.</param>
/// <param name="First">Whether the hub has no users, in which case the registered user becomes an administrator.</param>
internal sealed record RegistrationStatus(bool Open, bool First);

/// <summary>
/// The response of <c>POST /api/register</c>.
/// </summary>
/// <param name="Admin">Whether the registered user is an administrator.</param>
internal sealed record RegisterResult(bool Admin);

/// <summary>
/// The settings of the hub in <c>GET</c> and <c>PUT /api/admin/settings</c>.
/// </summary>
/// <param name="Registration">Whether registration is allowed if the hub has users.</param>
internal sealed record HubSettings(bool Registration);

/// <summary>
/// The body of <c>PUT /api/admin/settings</c>.
/// </summary>
internal sealed record SettingsRequest(bool Registration, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Registration = {Registration}");
        return true;
    }
}
