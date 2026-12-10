namespace AgentMailbox.Protocol.Files;

/// <summary>
/// The outcome of one operation of a batch.
/// </summary>
/// <param name="Result">The result if the operation succeeded.</param>
/// <param name="Error">The error code if the operation failed, see <see cref="ErrorCodes"/>.</param>
/// <param name="Detail">A description of the error.</param>
public sealed record FileBatchEntry(FileResult? Result = null, string? Error = null, string? Detail = null);
