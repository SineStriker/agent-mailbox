using System.Globalization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The retention and cleanup of messages and operation records, see <c>docs/Review.md</c> section 8.4.
/// </summary>
/// <remarks>
/// Stored times carry different UTC offsets, therefore every comparison converts both sides with <c>unixepoch</c>.
/// </remarks>
internal sealed partial class HubStore
{
    /// <summary>
    /// The shortest retention, in days.
    /// </summary>
    public const int MinRetentionDays = 7;

    /// <summary>
    /// The longest retention, in days.
    /// </summary>
    public const int MaxRetentionDays = 3650;

    private const string MessageRetentionKey = "message_retention_days";
    private const string AuditRetentionKey = "audit_retention_days";

    /// <summary>
    /// The SQL condition that a message <c>m</c> submitted before <c>$before</c> has finished: every recipient reached a final
    /// state that the sender has been notified of, and no review item of the message is pending.
    /// </summary>
    private const string RemovableMessage = """
        unixepoch(m.submitted_at, 'subsec') < unixepoch($before, 'subsec')
        AND NOT EXISTS (SELECT 1 FROM recipients r WHERE r.message_id = m.id
            AND (r.status NOT IN ('delivered', 'read', 'failed', 'rejected') OR r.notified_status <> r.status))
        AND NOT EXISTS (SELECT 1 FROM review_items i WHERE i.message_id = m.id AND i.status = 'pending')
        """;

    /// <summary>
    /// The SQL condition that a write <c>w</c> finished before <c>$before</c>.
    /// </summary>
    private const string RemovableWrite = """
        w.status IN ('done', 'rejected', 'expired') AND w.finished_at IS NOT NULL
        AND unixepoch(w.finished_at, 'subsec') < unixepoch($before, 'subsec')
        """;

    private const string RemovableAudit = "unixepoch(at, 'subsec') < unixepoch($before, 'subsec')";

    /// <summary>
    /// Returns the numbers of records and the size of the database file.
    /// </summary>
    public DataSummary Summarize()
    {
        lock (_lock)
        {
            return new DataSummary(
                Scalar("SELECT COUNT(*) FROM messages"),
                Scalar("SELECT COUNT(*) FROM file_audit"),
                Scalar("SELECT COUNT(*) FROM file_writes"),
                Scalar("SELECT page_count * page_size FROM pragma_page_count(), pragma_page_size()"),
                RetentionDays(MessageRetentionKey),
                RetentionDays(AuditRetentionKey));
        }
    }

    /// <summary>
    /// Returns the numbers of records that <see cref="RemoveBefore"/> would remove.
    /// </summary>
    public CleanupCounts CountRemovable(DateTimeOffset before)
    {
        lock (_lock)
        {
            (string, string?) cutoff = ("$before", Cutoff(before));
            return new CleanupCounts(
                Scalar($"SELECT COUNT(*) FROM messages m WHERE {RemovableMessage}", cutoff),
                Scalar($"SELECT COUNT(*) FROM file_audit WHERE {RemovableAudit}", cutoff),
                Scalar($"SELECT COUNT(*) FROM file_writes w WHERE {RemovableWrite}", cutoff));
        }
    }

    /// <summary>
    /// Removes the finished messages and the operation records older than <paramref name="before"/>.
    /// </summary>
    /// <param name="before">The cutoff time.</param>
    /// <param name="messages">Whether to remove messages, with their recipients, copies, review items and index entries.</param>
    /// <param name="audit">Whether to remove operation audit records and finished writes with their review items.</param>
    /// <returns>The numbers of removed messages, audit records and writes.</returns>
    public CleanupCounts RemoveBefore(DateTimeOffset before, bool messages, bool audit)
    {
        lock (_lock)
        {
            (string, string?) cutoff = ("$before", Cutoff(before));
            using SqliteTransaction transaction = _connection.BeginTransaction();
            long removedMessages = 0;
            long removedAudit = 0;
            long removedWrites = 0;
            if (messages)
            {
                Execute("CREATE TEMP TABLE IF NOT EXISTS removed_messages (id TEXT PRIMARY KEY); DELETE FROM removed_messages;");
                removedMessages = Run($"INSERT INTO removed_messages (id) SELECT m.id FROM messages m WHERE {RemovableMessage}", cutoff);
                Execute("""
                    DELETE FROM message_text WHERE message_id IN (SELECT id FROM removed_messages);
                    DELETE FROM review_items WHERE message_id IN (SELECT id FROM removed_messages);
                    DELETE FROM copies WHERE message_id IN (SELECT id FROM removed_messages);
                    DELETE FROM recipients WHERE message_id IN (SELECT id FROM removed_messages);
                    DELETE FROM messages WHERE id IN (SELECT id FROM removed_messages);
                    DELETE FROM removed_messages;
                    """);
                RemoveEmptyThreads();
            }

            if (audit)
            {
                removedAudit = Run($"DELETE FROM file_audit WHERE {RemovableAudit}", cutoff);
                Run($"DELETE FROM file_review_items WHERE write_id IN (SELECT w.id FROM file_writes w WHERE {RemovableWrite})", cutoff);
                removedWrites = Run($"DELETE FROM file_writes AS w WHERE {RemovableWrite}", cutoff);
            }

            transaction.Commit();
            return new CleanupCounts(removedMessages, removedAudit, removedWrites);
        }
    }

    /// <summary>
    /// Replaces the retention settings. <see langword="null"/> disables the automatic cleanup of a category.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if a value is outside <see cref="MinRetentionDays"/> to <see cref="MaxRetentionDays"/>.</exception>
    public void SetRetention(int? messageDays, int? auditDays)
    {
        foreach (int? days in new[] { messageDays, auditDays })
        {
            if (days is < MinRetentionDays or > MaxRetentionDays)
            {
                throw new ArgumentOutOfRangeException(nameof(messageDays), days, $"A retention must be between {MinRetentionDays} and {MaxRetentionDays} days.");
            }
        }

        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            SetRetentionDays(MessageRetentionKey, messageDays);
            SetRetentionDays(AuditRetentionKey, auditDays);
            transaction.Commit();
        }
    }

    /// <summary>
    /// Compacts the database file.
    /// </summary>
    public void Vacuum()
    {
        lock (_lock)
        {
            Execute("VACUUM");
        }
    }

    private int? RetentionDays(string key)
    {
        using SqliteCommand command = Command("SELECT value FROM settings WHERE key = $key", ("$key", key));
        return command.ExecuteScalar() is string value ? int.Parse(value, CultureInfo.InvariantCulture) : null;
    }

    private void SetRetentionDays(string key, int? days)
    {
        if (days is null)
        {
            Run("DELETE FROM settings WHERE key = $key", ("$key", key));
        }
        else
        {
            Run("INSERT INTO settings (key, value) VALUES ($key, $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value",
                ("$key", key), ("$value", days.Value.ToString(CultureInfo.InvariantCulture)));
        }
    }

    private long Scalar(string sql, params (string Name, string? Value)[] parameters)
    {
        using SqliteCommand command = Command(sql, parameters);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string Cutoff(DateTimeOffset before) => before.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
}

/// <summary>
/// The numbers of records of the hub and its retention settings, see <c>docs/Review.md</c> section 8.4.
/// </summary>
/// <param name="Messages">The number of messages.</param>
/// <param name="AuditRecords">The number of operation audit records.</param>
/// <param name="FileWrites">The number of write requests.</param>
/// <param name="DatabaseBytes">The size of the database file, without the write-ahead log.</param>
/// <param name="MessageRetentionDays">The retention of messages in days, or <see langword="null"/> for no automatic cleanup.</param>
/// <param name="AuditRetentionDays">The retention of operation records in days, or <see langword="null"/> for no automatic cleanup.</param>
internal sealed record DataSummary(long Messages, long AuditRecords, long FileWrites, long DatabaseBytes, int? MessageRetentionDays, int? AuditRetentionDays);

/// <summary>
/// The numbers of records that a cleanup removes or removed.
/// </summary>
internal sealed record CleanupCounts(long Messages, long AuditRecords, long FileWrites);
