using System.Text;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Lists the pending review items of the machine on behalf of an owner. The daemon forwards the
/// request to the hub and answers with <see cref="ReviewListResponse"/>.
/// </summary>
/// <remarks>
/// <see cref="object.ToString"/> omits the password.
/// </remarks>
/// <param name="User">The name of the owner.</param>
/// <param name="Password">The password of the owner.</param>
public sealed record ReviewListRequest(string User, string Password) : LocalRequest
{
    /// <inheritdoc />
    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"User = {User}");
        return true;
    }
}
