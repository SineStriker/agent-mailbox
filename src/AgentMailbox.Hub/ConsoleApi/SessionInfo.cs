namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Describes the logged-in user.
/// </summary>
/// <param name="User">The user name.</param>
/// <param name="Machines">The machines that the user owns, sorted.</param>
/// <param name="Admin">Whether the user is the root or an administrator, see <c>docs/Review.md</c> section 8.1.</param>
/// <param name="DisplayName">The display name of the user, or empty.</param>
/// <param name="Role">The role of the user, see <see cref="Storage.UserRole"/>.</param>
internal sealed record SessionInfo(string User, IReadOnlyList<string> Machines, bool Admin, string DisplayName = "", string Role = Storage.UserRole.User);

/// <summary>
/// A session in <c>GET /api/sessions</c>.
/// </summary>
/// <param name="Id">The identifier of the session, which cannot be used to log in.</param>
/// <param name="CreatedAt">The login time.</param>
/// <param name="LastSeen">The time of the last request, accurate to one minute.</param>
/// <param name="ExpiresAt">The end of the session, or <see langword="null"/> for a session without an end.</param>
/// <param name="Client">The User-Agent of the browser at login.</param>
/// <param name="Current">Whether the session is the one of the request.</param>
internal sealed record SessionEntry(string Id, DateTimeOffset CreatedAt, DateTimeOffset LastSeen, DateTimeOffset? ExpiresAt, string Client, bool Current);
