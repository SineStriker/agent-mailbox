namespace AgentMailbox.Hub.Storage;

/// <summary>
/// A hub user without the password, see <c>docs/Review.md</c> section 8.1.
/// </summary>
/// <param name="Name">The user name, which is used to log in.</param>
/// <param name="Role">The role, see <see cref="UserRole"/>.</param>
/// <param name="CreatedAt">The creation time.</param>
/// <param name="DisplayName">The name shown in the console, or empty.</param>
/// <param name="Group">The group, or empty.</param>
/// <param name="Note">The note of the administrators, or empty.</param>
/// <param name="Enabled">Whether the user may log in and confirm review actions.</param>
internal sealed record StoredUser(string Name, string Role, DateTimeOffset CreatedAt, string DisplayName = "", string Group = "", string Note = "", bool Enabled = true);
