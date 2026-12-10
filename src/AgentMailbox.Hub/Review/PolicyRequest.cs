namespace AgentMailbox.Hub.Review;

/// <summary>
/// The properties of a request that a review policy evaluates.
/// </summary>
/// <param name="FromMachine">The sending machine.</param>
/// <param name="FromAgent">The agent name of the sender.</param>
/// <param name="ToAgents">The agent names of the recipients in scope of the review stage.</param>
/// <param name="Kind">The message kind name.</param>
/// <param name="Op">The operation name.</param>
internal sealed record PolicyRequest(string FromMachine, string FromAgent, IReadOnlySet<string> ToAgents, string Kind, string Op)
{
    /// <summary>
    /// The operation name of a message.
    /// </summary>
    public const string MessageOp = "message";

    /// <summary>
    /// The operation name of a remote file write, introduced in milestone M4.
    /// </summary>
    public const string FileWriteOp = "fs_write";
}
