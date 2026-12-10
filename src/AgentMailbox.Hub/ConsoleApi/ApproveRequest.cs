namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The body of <c>POST /api/review/items/{id}/approve</c>.
/// </summary>
/// <param name="Subject">The edited subject, or <see langword="null"/> to keep the subject.</param>
/// <param name="Body">The edited body, or <see langword="null"/> to keep the body.</param>
internal sealed record ApproveRequest(string? Subject = null, string? Body = null);
