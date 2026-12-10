using System.Text;

using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Approves or rejects a review item of the machine on behalf of an owner. The daemon forwards the
/// request to the hub and answers with <see cref="ReviewActionResponse"/>.
/// </summary>
/// <remarks>
/// <see cref="object.ToString"/> omits the password.
/// </remarks>
/// <param name="User">The name of the owner.</param>
/// <param name="Password">The password of the owner.</param>
/// <param name="ItemId">The identifier of the review item.</param>
/// <param name="Action">The decision.</param>
/// <param name="Subject">The edited subject when approving, or <see langword="null"/> to keep the subject.</param>
/// <param name="Body">The edited body when approving, or <see langword="null"/> to keep the body.</param>
/// <param name="Comment">The rejection comment, or <see langword="null"/>.</param>
public sealed record ReviewActionRequest(
    string User,
    string Password,
    string ItemId,
    ReviewAction Action,
    string? Subject = null,
    string? Body = null,
    string? Comment = null) : LocalRequest
{
    /// <inheritdoc />
    protected override bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"User = {User}, ItemId = {ItemId}, Action = {Action}");
        return true;
    }
}
