namespace AgentMailbox.Daemon.Storage;

/// <summary>
/// One line of the audit log, see <c>docs/Design.md</c> section 6.2, item 5.
/// </summary>
/// <param name="At">The time the operation finished.</param>
/// <param name="Source">The requesting machine.</param>
/// <param name="Agent">The requesting agent.</param>
/// <param name="Root">The root named in the request.</param>
/// <param name="Operation">The operation.</param>
/// <param name="Path">The path relative to the root, as requested.</param>
/// <param name="Result"><c>ok</c>, or the error code.</param>
/// <param name="Sha256">The SHA-256 of the file read, or of the file after a write operation, if any.</param>
/// <param name="PreviousSha256">The SHA-256 of the file before a write operation, if any.</param>
/// <param name="Destination">The destination path of a move, as requested.</param>
/// <param name="WriteId">The identifier of the reviewed write that the request previews or executes, as named by the hub.</param>
internal sealed record AuditEntry(
    DateTimeOffset At,
    string Source,
    string Agent,
    string Root,
    string Operation,
    string Path,
    string Result,
    string? Sha256 = null,
    string? PreviousSha256 = null,
    string? Destination = null,
    string? WriteId = null);
