namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The roles of hub users, see <c>docs/Review.md</c> section 8.1.
/// </summary>
internal static class UserRole
{
    /// <summary>
    /// The single superuser. Changes roles, manages administrators, registers machines, controls registration and cleans up data.
    /// </summary>
    public const string Root = "root";

    /// <summary>
    /// Manages ordinary users and ownerships, and reads all machines, messages and audit records. The role grants no review rights.
    /// </summary>
    public const string Admin = "admin";

    /// <summary>
    /// Reviews the items of owned machines and reads the messages of owned machines.
    /// </summary>
    public const string User = "user";

    /// <summary>
    /// Returns whether <paramref name="role"/> is a known role.
    /// </summary>
    public static bool IsValid(string role) => role is Root or Admin or User;

    /// <summary>
    /// Returns whether <paramref name="role"/> may use the administration pages, which <see cref="Root"/> and <see cref="Admin"/> may.
    /// </summary>
    public static bool IsAdministrator(string? role) => role is Root or Admin;

    /// <summary>
    /// Returns the rank of <paramref name="role"/>: 2 for <see cref="Root"/>, 1 for <see cref="Admin"/>, 0 otherwise.
    /// </summary>
    /// <remarks>
    /// A user may change another user in the console only if the rank of the user is strictly higher.
    /// </remarks>
    public static int Rank(string? role) => role switch
    {
        Root => 2,
        Admin => 1,
        _ => 0,
    };
}
