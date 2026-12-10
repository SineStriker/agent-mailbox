using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Messages;

/// <summary>
/// Specifies the purpose of a message.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<MessageKind>))]
public enum MessageKind
{
    /// <summary>
    /// A general message.
    /// </summary>
    [JsonStringEnumMemberName("message")]
    Message,

    /// <summary>
    /// A task assigned to the recipient.
    /// </summary>
    [JsonStringEnumMemberName("task")]
    Task,

    /// <summary>
    /// The result of a task.
    /// </summary>
    [JsonStringEnumMemberName("result")]
    Result,

    /// <summary>
    /// A question that expects an answer.
    /// </summary>
    [JsonStringEnumMemberName("question")]
    Question,
}
