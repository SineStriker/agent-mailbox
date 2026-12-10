using System.Text;

using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// Sent by a daemon to approve or reject a review item of its machine on behalf of an owner.
/// The hub answers with <see cref="ReviewResponseFrame"/>.
/// </summary>
/// <remarks>
/// <see cref="object.ToString"/> omits the password.
/// </remarks>
/// <param name="RequestId">The identifier that the response repeats.</param>
/// <param name="User">The name of the owner.</param>
/// <param name="Password">The password of the owner.</param>
/// <param name="ItemId">The identifier of the review item.</param>
/// <param name="Action">The decision.</param>
/// <param name="Subject">The edited subject if <paramref name="Action"/> is <see cref="ReviewAction.Approve"/>, or <see langword="null"/> to keep the subject.</param>
/// <param name="Body">The edited body if <paramref name="Action"/> is <see cref="ReviewAction.Approve"/>, or <see langword="null"/> to keep the body.</param>
/// <param name="Comment">The rejection comment if <paramref name="Action"/> is <see cref="ReviewAction.Reject"/>, or <see langword="null"/>.</param>
public sealed record ReviewActionFrame(
    string RequestId,
    string User,
    string Password,
    string ItemId,
    ReviewAction Action,
    string? Subject = null,
    string? Body = null,
    string? Comment = null) : Frame
{
    /// <inheritdoc />
    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"RequestId = {RequestId}, User = {User}, ItemId = {ItemId}, Action = {Action}");
        return true;
    }
}
