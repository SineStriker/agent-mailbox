using System.Text;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by a daemon to list the pending review items of its machine on behalf of an owner.
/// The hub answers with <see cref="ReviewResponseFrame"/>.
/// </summary>
/// <remarks>
/// Each request carries the password of the owner because the terminal review commands keep no
/// session, see <c>docs/Review.md</c> section 7. <see cref="object.ToString"/> omits the password.
/// </remarks>
/// <param name="RequestId">The identifier that the response repeats.</param>
/// <param name="User">The name of the owner.</param>
/// <param name="Password">The password of the owner.</param>
public sealed record ReviewListFrame(string RequestId, string User, string Password) : Frame
{
    /// <inheritdoc />
    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"RequestId = {RequestId}, User = {User}");
        return true;
    }
}
