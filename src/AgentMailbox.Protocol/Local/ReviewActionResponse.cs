using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Reports that the hub applied a review action.
/// </summary>
/// <param name="ItemId">The identifier of the review item.</param>
/// <param name="Action">The applied decision.</param>
public sealed record ReviewActionResponse(string ItemId, ReviewAction Action) : LocalResponse;
