using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Review;

/// <summary>
/// Specifies the decision of a review action.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewAction>))]
public enum ReviewAction
{
    /// <summary>
    /// Approves the item, optionally after editing the subject and the body.
    /// </summary>
    [JsonStringEnumMemberName("approve")]
    Approve,

    /// <summary>
    /// Rejects the item and sends a rejection notice to the sending agent.
    /// </summary>
    [JsonStringEnumMemberName("reject")]
    Reject,
}
