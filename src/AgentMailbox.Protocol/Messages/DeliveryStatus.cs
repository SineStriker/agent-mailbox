using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Specifies the delivery state of a message for one recipient.
/// </summary>
/// <remarks>
/// The states and their transitions are specified in <c>docs/Design.md</c> section 5.2 and <c>docs/Review.md</c> section 4.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter<DeliveryStatus>))]
public enum DeliveryStatus
{
    /// <summary>
    /// The message is in the local queue of the sending daemon.
    /// </summary>
    [JsonStringEnumMemberName("queued")]
    Queued,

    /// <summary>
    /// The hub has stored the message.
    /// </summary>
    [JsonStringEnumMemberName("submitted")]
    Submitted,

    /// <summary>
    /// The message waits for the outbound review by an owner of the sending machine.
    /// </summary>
    [JsonStringEnumMemberName("outbound_review")]
    OutboundReview,

    /// <summary>
    /// The message waits for the inbound review by an owner of the receiving machine.
    /// </summary>
    [JsonStringEnumMemberName("inbound_review")]
    InboundReview,

    /// <summary>
    /// The message passed review and waits for the daemon of the recipient.
    /// </summary>
    [JsonStringEnumMemberName("routed")]
    Routed,

    /// <summary>
    /// The daemon of the recipient has stored the message.
    /// </summary>
    [JsonStringEnumMemberName("delivered")]
    Delivered,

    /// <summary>
    /// The recipient agent has read the message.
    /// </summary>
    [JsonStringEnumMemberName("read")]
    Read,

    /// <summary>
    /// The hub rejected the message, for example because a recipient machine is unknown.
    /// </summary>
    [JsonStringEnumMemberName("failed")]
    Failed,

    /// <summary>
    /// An owner rejected the message in the outbound or inbound review.
    /// </summary>
    [JsonStringEnumMemberName("rejected")]
    Rejected,
}
