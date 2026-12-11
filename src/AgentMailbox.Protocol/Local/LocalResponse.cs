using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// The base type of responses sent by the local daemon to the CLI.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(SendResponse), "send")]
[JsonDerivedType(typeof(InboxResponse), "inbox")]
[JsonDerivedType(typeof(ReadResponse), "read")]
[JsonDerivedType(typeof(SentResponse), "sent")]
[JsonDerivedType(typeof(StatusResponse), "status")]
[JsonDerivedType(typeof(ReviewListResponse), "review_list")]
[JsonDerivedType(typeof(ReviewActionResponse), "review_action")]
[JsonDerivedType(typeof(FileResponse), "file")]
[JsonDerivedType(typeof(WakeResponse), "wake")]
[JsonDerivedType(typeof(WaitResponse), "wait")]
[JsonDerivedType(typeof(AgentResponse), "agent")]
[JsonDerivedType(typeof(DirectoryResponse), "directory")]
[JsonDerivedType(typeof(ThreadResponse), "thread")]
[JsonDerivedType(typeof(ErrorResponse), "error")]
public abstract record LocalResponse;
