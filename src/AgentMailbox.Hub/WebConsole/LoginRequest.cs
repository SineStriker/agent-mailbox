using System.Text;

namespace AgentMailbox.Hub.WebConsole;

/// <summary>
/// The body of <c>POST /api/login</c>.
/// </summary>
/// <remarks>
/// <see cref="object.ToString"/> omits the password.
/// </remarks>
/// <param name="User">The user name.</param>
/// <param name="Password">The password.</param>
internal sealed record LoginRequest(string User, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"User = {User}");
        return true;
    }
}
