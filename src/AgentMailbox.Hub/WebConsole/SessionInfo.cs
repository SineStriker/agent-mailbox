namespace AgentMailbox.Hub.WebConsole;

/// <summary>
/// Describes the logged-in user.
/// </summary>
/// <param name="User">The user name.</param>
/// <param name="Machines">The machines that the user owns, sorted.</param>
internal sealed record SessionInfo(string User, IReadOnlyList<string> Machines);
