using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

/// <summary>
/// Tests the retention and cleanup of messages and operation records, see <c>docs/Review.md</c> section 8.4.
/// </summary>
public sealed class HubStoreRetentionTests : IDisposable
{
    private static readonly HashSet<string> None = [];
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Old = Now.AddDays(-100);

    private readonly string _dir = Directory.CreateTempSubdirectory("amb-retention-").FullName;
    private readonly HubStore _store;

    public HubStoreRetentionTests()
    {
        _store = new HubStore(DatabasePath);
        _store.AddMachine("ws1", "hash-ws1");
        _store.AddMachine("gpu2", "hash-gpu2");
    }

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>
    /// Stores a message submitted at <paramref name="submitted"/> whose recipient has <paramref name="status"/>, of which the
    /// sender was notified if <paramref name="notified"/>.
    /// </summary>
    private string AddMessage(string subject, DateTimeOffset submitted, string status, bool notified = true)
    {
        string id = MessageId.New();
        _store.InsertMessage(new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse("codex@gpu2")],
            Subject = subject,
            Body = "body",
            CreatedAt = submitted,
        }, false, None);
        Sql($"""
            UPDATE messages SET submitted_at = '{submitted:O}' WHERE id = '{id}';
            UPDATE recipients SET status = '{status}', notified_status = '{(notified ? status : "submitted")}' WHERE message_id = '{id}';
            """);
        return id;
    }

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private long Rows(string table, string messageId)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table} WHERE message_id = $id";
        command.Parameters.AddWithValue("$id", messageId);
        return (long)command.ExecuteScalar()!;
    }

    private string[] Subjects() => [.. _store.QueryMessages(null, null, null, 0, 100).Items.Select(m => m.Message.Subject).Order()];

    private void AddAudit(DateTimeOffset at) =>
        _store.AddFileAudit(new FileAuditRecord(at, "ws1", "claude", "gpu2", "work", "read", "a.txt", "ok", null));

    private void AddWrite(string id, string status, DateTimeOffset? finished)
    {
        string finishedAt = finished is { } time ? $"'{time:O}'" : "NULL";
        Sql($"""
            INSERT INTO file_writes (id, source, agent, target, query_json, display_json, status, created_at, finished_at)
            VALUES ('{id}', 'ws1', 'claude', 'gpu2', '{"{}"}', '{"{}"}', '{status}', '{Old:O}', {finishedAt});
            INSERT INTO file_review_items (id, write_id, stage, machine, status, created_at)
            VALUES ('r-{id}', '{id}', 'inbound', 'gpu2', 'approved', '{Old:O}');
            """);
    }

    [Fact]
    public void RemoveBefore_RemovesOnlyFinishedAndNotifiedMessagesBeforeTheCutoff()
    {
        string delivered = AddMessage("old delivered", Old, "delivered");
        AddMessage("old read", Old, "read");
        AddMessage("old rejected", Old, "rejected");
        AddMessage("old routed", Old, "routed");
        AddMessage("old inbound review", Old, "inbound_review");
        AddMessage("old read not notified", Old, "read", notified: false);
        AddMessage("new read", Now, "read");

        Assert.Equal(new CleanupCounts(3, 0, 0), _store.CountRemovable(Now.AddDays(-30)));
        Assert.Equal(new CleanupCounts(3, 0, 0), _store.RemoveBefore(Now.AddDays(-30), messages: true, audit: false));

        Assert.Equal(["new read", "old inbound review", "old read not notified", "old routed"], Subjects());
        Assert.Equal((0, 0, 0), (Rows("recipients", delivered), Rows("copies", delivered), Rows("message_text", delivered)));
        Assert.Empty(_store.QueryMessages(null, null, "old delivered", 0, 10).Items);
    }

    [Fact]
    public void RemoveBefore_ComparesInstantsAcrossUtcOffsets()
    {
        // 09:00 at +09:00 is 00:00 UTC, which is before a cutoff of 01:00 UTC although its text sorts after it.
        AddMessage("tokyo", new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.FromHours(9)), "read");

        Assert.Equal(0, _store.CountRemovable(new DateTimeOffset(2025, 12, 31, 23, 0, 0, TimeSpan.Zero)).Messages);
        Assert.Equal(1, _store.CountRemovable(new DateTimeOffset(2026, 1, 1, 1, 0, 0, TimeSpan.Zero)).Messages);
    }

    [Fact]
    public void RemoveBefore_KeepsMessagesWithPendingReviewItems()
    {
        string id = AddMessage("held", Old, "read");
        Sql($"""
            INSERT INTO review_items (id, message_id, stage, machine, status, content_json, created_at)
            VALUES ('item-1', '{id}', 'inbound', 'gpu2', 'pending', '{"{}"}', '{Old:O}');
            """);

        Assert.Equal(0, _store.RemoveBefore(Now, messages: true, audit: false).Messages);

        Sql("UPDATE review_items SET status = 'approved'");
        Assert.Equal(1, _store.RemoveBefore(Now, messages: true, audit: false).Messages);
        Assert.Equal(0, Rows("review_items", id));
    }

    [Fact]
    public void RemoveBefore_RemovesAuditRecordsAndFinishedWrites()
    {
        AddAudit(Old);
        AddAudit(Now);
        AddWrite("done-old", "done", Old);
        AddWrite("expired-old", "expired", Old);
        AddWrite("done-new", "done", Now);
        AddWrite("approved-old", "approved", null);
        AddMessage("old read", Old, "read");

        Assert.Equal(new CleanupCounts(1, 1, 2), _store.CountRemovable(Now.AddDays(-30)));
        Assert.Equal(new CleanupCounts(0, 1, 2), _store.RemoveBefore(Now.AddDays(-30), messages: false, audit: true));

        DataSummary summary = _store.Summarize();
        Assert.Equal((1L, 1L, 2L), (summary.Messages, summary.AuditRecords, summary.FileWrites));
        Assert.Single(_store.QueryFileAudit(null, null, null, 0, 10).Items);
    }

    [Fact]
    public void Retention_DefaultsToNoneAndRejectsOutOfRange()
    {
        Assert.Equal((null, null), (_store.Summarize().MessageRetentionDays, _store.Summarize().AuditRetentionDays));

        _store.SetRetention(30, 3650);
        Assert.Equal((30, 3650), (_store.Summarize().MessageRetentionDays, _store.Summarize().AuditRetentionDays));
        _store.SetRetention(null, 7);
        Assert.Equal((null, 7), (_store.Summarize().MessageRetentionDays, _store.Summarize().AuditRetentionDays));

        Assert.Throws<ArgumentOutOfRangeException>(() => _store.SetRetention(6, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => _store.SetRetention(null, 3651));
        Assert.Equal(7, _store.Summarize().AuditRetentionDays);
    }

    [Fact]
    public void Apply_RemovesEachCategoryByItsOwnRetention()
    {
        AddMessage("100 days", Old, "read");
        AddMessage("10 days", Now.AddDays(-10), "read");
        AddAudit(Old);
        AddAudit(Now.AddDays(-10));

        Assert.Equal(new CleanupCounts(0, 0, 0), RetentionService.Apply(_store, Now));

        _store.SetRetention(30, 7);
        Assert.Equal(new CleanupCounts(1, 2, 0), RetentionService.Apply(_store, Now));
        Assert.Equal(["10 days"], Subjects());
    }

    [Fact]
    public void Vacuum_KeepsTheData()
    {
        AddMessage("kept", Now, "read");
        _store.Vacuum();

        Assert.Equal(["kept"], Subjects());
        Assert.True(_store.Summarize().DatabaseBytes > 0);
    }
}
