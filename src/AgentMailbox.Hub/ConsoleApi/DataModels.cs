using System.Text;

namespace AgentMailbox.Hub.ConsoleApi;

// The request bodies of the data retention API, see docs/Review.md section 8.4.
// ToString of every request with a password omits the password.

/// <summary>
/// The body of <c>POST /api/admin/data/cleanup</c>.
/// </summary>
/// <param name="Before">The cutoff time, with a UTC offset.</param>
/// <param name="Messages">Whether to remove finished messages.</param>
/// <param name="Audit">Whether to remove operation audit records and finished writes.</param>
/// <param name="Password">The password of the current user.</param>
internal sealed record CleanupRequest(string Before, bool Messages, bool Audit, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"Before = {Before}, Messages = {Messages}, Audit = {Audit}");
        return true;
    }
}

/// <summary>
/// The body of <c>PUT /api/admin/data/retention</c>.
/// </summary>
/// <param name="MessageRetentionDays">The retention of messages in days, or <see langword="null"/> for no automatic cleanup.</param>
/// <param name="AuditRetentionDays">The retention of operation records in days, or <see langword="null"/> for no automatic cleanup.</param>
/// <param name="Password">The password of the current user.</param>
internal sealed record RetentionRequest(int? MessageRetentionDays, int? AuditRetentionDays, string Password)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append($"MessageRetentionDays = {MessageRetentionDays}, AuditRetentionDays = {AuditRetentionDays}");
        return true;
    }
}
