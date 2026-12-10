namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The body of <c>POST /api/review/items/{id}/reject</c>.
/// </summary>
/// <param name="Comment">The rejection comment, or <see langword="null"/>.</param>
internal sealed record RejectRequest(string? Comment = null);
