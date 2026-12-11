using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// The base type of requests sent by the CLI to the local daemon.
/// </summary>
/// <remarks>
/// Each request and each response occupies one line of UTF-8 JSON on the local socket.
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SendRequest), "send")]
[JsonDerivedType(typeof(InboxRequest), "inbox")]
[JsonDerivedType(typeof(ReadRequest), "read")]
[JsonDerivedType(typeof(SentRequest), "sent")]
[JsonDerivedType(typeof(StatusRequest), "status")]
[JsonDerivedType(typeof(ReviewListRequest), "review_list")]
[JsonDerivedType(typeof(ReviewActionRequest), "review_action")]
[JsonDerivedType(typeof(FileRequest), "file")]
[JsonDerivedType(typeof(WakeSetRequest), "wake_set")]
[JsonDerivedType(typeof(WakeShowRequest), "wake_show")]
[JsonDerivedType(typeof(WakeClearRequest), "wake_clear")]
[JsonDerivedType(typeof(WaitRequest), "wait")]
[JsonDerivedType(typeof(AgentSetRequest), "agent_set")]
[JsonDerivedType(typeof(AgentShowRequest), "agent_show")]
[JsonDerivedType(typeof(AgentClearRequest), "agent_clear")]
[JsonDerivedType(typeof(DirectoryRequest), "directory")]
[JsonDerivedType(typeof(ThreadRequest), "thread")]
public abstract record LocalRequest;
