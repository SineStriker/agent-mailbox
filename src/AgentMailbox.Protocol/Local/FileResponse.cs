using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Answers <see cref="FileRequest"/>.
/// </summary>
/// <param name="Result">The result of the operation.</param>
public sealed record FileResponse(FileResult Result) : LocalResponse;
