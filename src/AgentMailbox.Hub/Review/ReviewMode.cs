using System.Text.Json.Serialization;

namespace AgentMailbox.Hub.Review;

/// <summary>
/// Specifies whether a request passes a review stage automatically.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReviewMode>))]
internal enum ReviewMode
{
    /// <summary>
    /// The request passes without review.
    /// </summary>
    [JsonStringEnumMemberName("auto")]
    Auto,

    /// <summary>
    /// The request waits until an owner approves or rejects it.
    /// </summary>
    [JsonStringEnumMemberName("review")]
    Review,
}
