using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Specifies the delivery state of a message for one recipient.
/// </summary>
/// <remarks>
/// The review states of <c>docs/Design.md</c> section 5.2 are added in milestone M2.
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
}
