using AgentMailbox.Protocol.Files;

namespace AgentMailbox.Daemon.Files;

/// <summary>
/// The result or the error of a file operation.
/// </summary>
/// <param name="Result">The result if the operation succeeded.</param>
/// <param name="Error">An error code from <see cref="Protocol.ErrorCodes"/> if the operation failed.</param>
/// <param name="Detail">A human-readable description of the error.</param>
internal sealed record FileOutcome(FileResult? Result, string? Error = null, string? Detail = null)
{
    /// <summary>
    /// Returns a failed outcome.
    /// </summary>
    public static FileOutcome Fail(string error, string detail) => new(null, error, detail);
}
