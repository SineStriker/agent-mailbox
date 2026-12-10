using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Review;

/// <summary>
/// Specifies the review stage of a review item, see <c>docs/Review.md</c> section 5.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewStage>))]
public enum ReviewStage
{
    /// <summary>
    /// The review by an owner of the sending machine.
    /// </summary>
    [JsonStringEnumMemberName("outbound")]
    Outbound,

    /// <summary>
    /// The review by an owner of a receiving machine.
    /// </summary>
    [JsonStringEnumMemberName("inbound")]
    Inbound,
}
