namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Describes the logged-in user.
/// </summary>
/// <param name="User">The user name.</param>
/// <param name="Machines">The machines that the user owns, sorted.</param>
/// <param name="Admin">Whether the user is an administrator, see <c>docs/Review.md</c> section 8.1.</param>
internal sealed record SessionInfo(string User, IReadOnlyList<string> Machines, bool Admin);
