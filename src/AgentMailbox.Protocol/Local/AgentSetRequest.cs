namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Creates or changes the profile of an agent. A <see langword="null"/> field keeps its value, an empty field clears it.
/// The daemon answers with <see cref="AgentResponse"/>.
/// </summary>
public sealed record AgentSetRequest(
    string Agent,
    string? Harness = null,
    string? HarnessVersion = null,
    string? Model = null,
    string? Description = null,
    string? Workdir = null,
    string? Session = null) : LocalRequest;
