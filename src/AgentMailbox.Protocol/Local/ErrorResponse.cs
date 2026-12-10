namespace AgentMailbox.Protocol.Local;

/// <summary>
/// Reports that the daemon rejected a request.
/// </summary>
/// <param name="Code">A machine-readable error code from <see cref="ErrorCodes"/>.</param>
/// <param name="Detail">A human-readable description.</param>
public sealed record ErrorResponse(string Code, string Detail) : LocalResponse;
