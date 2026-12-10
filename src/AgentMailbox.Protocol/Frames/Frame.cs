using System.Text.Json.Serialization;

namespace AgentMailbox.Protocol.Frames;

/// <summary>
/// The base type of frames exchanged between the hub and a daemon over WebSocket.
/// </summary>
/// <remarks>
/// Each WebSocket text message carries one frame. The <c>type</c> property selects the derived type.
/// The protocol defines no frame that executes a command, as required by <c>docs/Design.md</c> section 3.1.
/// </remarks>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(HelloFrame), "hello")]
[JsonDerivedType(typeof(MessageSendFrame), "msg.send")]
[JsonDerivedType(typeof(MessageSubmittedFrame), "msg.submitted")]
[JsonDerivedType(typeof(MessageDeliverFrame), "msg.deliver")]
[JsonDerivedType(typeof(MessageAckFrame), "msg.ack")]
[JsonDerivedType(typeof(MessageReceiptFrame), "msg.receipt")]
[JsonDerivedType(typeof(ReviewListFrame), "review.list")]
[JsonDerivedType(typeof(ReviewActionFrame), "review.action")]
[JsonDerivedType(typeof(ReviewResponseFrame), "review.response")]
[JsonDerivedType(typeof(ReviewNotifyFrame), "review.notify")]
[JsonDerivedType(typeof(MachineInfoFrame), "machine.info")]
[JsonDerivedType(typeof(DirectoryListFrame), "directory.list")]
[JsonDerivedType(typeof(DirectoryResponseFrame), "directory.response")]
[JsonDerivedType(typeof(FileRequestFrame), "fs.request")]
[JsonDerivedType(typeof(FileResponseFrame), "fs.response")]
[JsonDerivedType(typeof(ErrorFrame), "error")]
public abstract record Frame;
