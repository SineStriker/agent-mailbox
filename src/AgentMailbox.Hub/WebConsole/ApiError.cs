namespace AgentMailbox.Hub.WebConsole;

/// <summary>
/// The body of an error response of the console API.
/// </summary>
/// <param name="Code">An error code from <see cref="Protocol.ErrorCodes"/>, or <c>csrf</c>.</param>
/// <param name="Detail">A human-readable description.</param>
internal sealed record ApiError(string Code, string Detail);
