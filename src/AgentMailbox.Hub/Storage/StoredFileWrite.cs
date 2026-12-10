using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// A file write held by the hub for review, see <c>docs/FileTool.md</c> section 12.1.
/// </summary>
/// <param name="Id">The identifier, returned to the requesting agent as <see cref="FileResult.PendingReview"/>.</param>
/// <param name="Source">The requesting machine.</param>
/// <param name="Agent">The requesting agent.</param>
/// <param name="Target">The machine that performs the write.</param>
/// <param name="Query">The write operation or batch, with the expected hashes fixed by the preview.</param>
/// <param name="Status">The state, one of the constants of this type.</param>
/// <param name="ApprovedAt">The time of the last approval, or <see langword="null"/> before it.</param>
internal sealed record StoredFileWrite(string Id, string Source, string Agent, string Target, FileQuery Query, string Status, DateTimeOffset? ApprovedAt = null)
{
    /// <summary>
    /// The write waits for the review of the requesting machine.
    /// </summary>
    public const string OutboundReview = "outbound_review";

    /// <summary>
    /// The write waits for the review of the target machine.
    /// </summary>
    public const string InboundReview = "inbound_review";

    /// <summary>
    /// Every required review approved the write, and it waits for its target.
    /// </summary>
    public const string Approved = "approved";

    /// <summary>
    /// The hub sent the write to its target and waits for the response.
    /// </summary>
    public const string Executing = "executing";

    /// <summary>
    /// The target answered, successfully or not.
    /// </summary>
    public const string Done = "done";

    /// <summary>
    /// An owner rejected the write.
    /// </summary>
    public const string Rejected = "rejected";

    /// <summary>
    /// The target did not connect within the expiry period after the approval.
    /// </summary>
    public const string Expired = "expired";
}
