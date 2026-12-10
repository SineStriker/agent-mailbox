using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Requests a file operation on <see cref="Machine"/>. The daemon answers with <see cref="FileResponse"/>.
/// </summary>
/// <remarks>
/// The daemon performs an operation on its own machine itself, with the same root permissions and
/// audit as a remote request. It forwards an operation on another machine through the hub.
/// </remarks>
/// <param name="Agent">The requesting agent.</param>
/// <param name="Machine">The machine that performs the operation.</param>
/// <param name="Query">The operation.</param>
public sealed record FileRequest(string Agent, string Machine, FileQuery Query) : LocalRequest;
