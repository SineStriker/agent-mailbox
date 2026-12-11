using System.Text;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The body of <c>POST /api/login</c>.
/// </summary>
/// <remarks>
/// <see cref="object.ToString"/> omits the password.
/// </remarks>
/// <param name="User">The user name.</param>
/// <param name="Password">The password.</param>
/// <param name="Lifetime">The lifetime of the session: <c>1d</c>, <c>7d</c>, <c>30d</c> or <c>never</c>, or <see langword="null"/> for <see cref="ConsoleSessionStore.DefaultLifetime"/>.</param>
internal sealed record LoginRequest(string User, string Password, string? Lifetime = null)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"User = {User}, Lifetime = {Lifetime}");
        return true;
    }
}
