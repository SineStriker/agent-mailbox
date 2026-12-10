namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The roles of hub users, see <c>docs/Review.md</c> section 8.1.
/// </summary>
internal static class UserRole
{
    /// <summary>
    /// Manages users, machines and ownerships, and reads all messages and audit records. The role grants no review rights.
    /// </summary>
    public const string Admin = "admin";

    /// <summary>
    /// Reviews the items of owned machines and reads the messages of owned machines.
    /// </summary>
    public const string User = "user";

    /// <summary>
    /// Returns whether <paramref name="role"/> is a known role.
    /// </summary>
    public static bool IsValid(string role) => role is Admin or User;
}
