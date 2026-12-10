using System.Globalization;
using System.Text.Json;

using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Files;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;
using AgentMailbox.Protocol.Serialization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// Stores file writes held for review, see <c>docs/FileTool.md</c> section 12.
/// </summary>
internal sealed partial class HubStore
{
    private const string FileItemColumns = "i.id, i.stage, i.machine, i.status, w.display_json, i.decided_by, i.comment, i.created_at, i.write_id";

    /// <summary>
    /// Stores a held write and the review item of its first stage.
    /// </summary>
    /// <param name="write">The write. Its status must be the status of <paramref name="stage"/>.</param>
    /// <param name="display">The description of the write shown to reviewers.</param>
    /// <param name="stage">The first review stage.</param>
    /// <param name="machine">The machine whose owners review the first stage.</param>
    public void AddFileWrite(StoredFileWrite write, MailMessage display, ReviewStage stage, string machine)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            Run("""
                INSERT INTO file_writes (id, source, agent, target, query_json, display_json, status, created_at)
                VALUES ($id, $source, $agent, $target, $query, $display, $status, $now)
                """,
                ("$id", write.Id), ("$source", write.Source), ("$agent", write.Agent), ("$target", write.Target),
                ("$query", JsonSerializer.Serialize(write.Query, ProtocolJsonContext.Default.FileQuery)),
                ("$display", SerializeMessage(display)), ("$status", write.Status), ("$now", Now()));
            InsertFileItem(write.Id, stage, machine);
            transaction.Commit();
        }
    }

    /// <summary>
    /// Approves a pending file review item of a machine owned by <paramref name="userName"/>.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="userName">The deciding owner.</param>
    /// <param name="inboundReview">For an outbound item: whether the inbound policy of the target requires a review, which creates the inbound item.</param>
    /// <returns>The outcome, and the write if it became approved for execution.</returns>
    public (ReviewOutcome Outcome, string? ApprovedWriteId) ApproveFileItem(string itemId, string userName, bool inboundReview)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            if (DecideFileItem(itemId, userName, ReviewItem.Approved, comment: null) is not { } decided)
            {
                return (FileDecisionFailure(itemId, userName), null);
            }

            string? approved = null;
            if (decided.Stage == ReviewStage.Outbound && inboundReview)
            {
                Run("UPDATE file_writes SET status = $status WHERE id = $id", ("$status", StoredFileWrite.InboundReview), ("$id", decided.WriteId));
                InsertFileItem(decided.WriteId, ReviewStage.Inbound, decided.Target);
            }
            else
            {
                Run("UPDATE file_writes SET status = $status, approved_at = $now WHERE id = $id",
                    ("$status", StoredFileWrite.Approved), ("$now", Now()), ("$id", decided.WriteId));
                approved = decided.WriteId;
            }

            transaction.Commit();
            return (ReviewOutcome.Done, approved);
        }
    }

    /// <summary>
    /// Rejects a pending file review item of a machine owned by <paramref name="userName"/> and stores <paramref name="notice"/> for the requesting agent.
    /// </summary>
    public ReviewOutcome RejectFileItem(string itemId, string userName, string comment, MailMessage notice)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            if (DecideFileItem(itemId, userName, ReviewItem.Rejected, comment) is not { } decided)
            {
                return FileDecisionFailure(itemId, userName);
            }

            Run("UPDATE file_writes SET status = $status, finished_at = $now WHERE id = $id",
                ("$status", StoredFileWrite.Rejected), ("$now", Now()), ("$id", decided.WriteId));
            InsertNotice(notice, SerializeMessage(notice));
            transaction.Commit();
            return ReviewOutcome.Done;
        }
    }

    /// <summary>
    /// Returns the held write <paramref name="writeId"/>, or <see langword="null"/> if it does not exist.
    /// </summary>
    public StoredFileWrite? GetFileWrite(string writeId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT id, source, agent, target, query_json, status, approved_at FROM file_writes WHERE id = $id", ("$id", writeId));
            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            return new StoredFileWrite(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                JsonSerializer.Deserialize(reader.GetString(4), ProtocolJsonContext.Default.FileQuery)
                    ?? throw new InvalidDataException("A stored file query is null."),
                reader.GetString(5),
                reader.IsDBNull(6) ? null : DateTimeOffset.Parse(reader.GetString(6), CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// Returns the approved writes to <paramref name="target"/> in the order of their approval.
    /// </summary>
    public IReadOnlyList<string> ApprovedFileWrites(string target)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT id FROM file_writes WHERE target = $target AND status = 'approved' ORDER BY approved_at, id", ("$target", target));
            return ReadStrings(command);
        }
    }

    /// <summary>
    /// Returns the approved writes that were approved before <paramref name="cutoff"/>.
    /// </summary>
    public IReadOnlyList<string> StaleFileWrites(DateTimeOffset cutoff)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT id FROM file_writes WHERE status = 'approved' AND approved_at < $cutoff ORDER BY approved_at",
                ("$cutoff", cutoff.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)));
            return ReadStrings(command);
        }
    }

    /// <summary>
    /// Changes an approved write to executing, so that only one caller executes it.
    /// </summary>
    /// <returns>Whether the write was approved and is now claimed by the caller.</returns>
    public bool ClaimFileWrite(string writeId)
    {
        lock (_lock)
        {
            return Run("UPDATE file_writes SET status = 'executing' WHERE id = $id AND status = 'approved'", ("$id", writeId)) == 1;
        }
    }

    /// <summary>
    /// Returns a claimed write to the approved state, after its target could not be reached.
    /// </summary>
    public void ReleaseFileWrite(string writeId)
    {
        lock (_lock)
        {
            Run("UPDATE file_writes SET status = 'approved' WHERE id = $id AND status = 'executing'", ("$id", writeId));
        }
    }

    /// <summary>
    /// Records the final state of a write and stores <paramref name="notice"/> for the requesting agent.
    /// </summary>
    /// <param name="writeId">The write.</param>
    /// <param name="fromStatus">The state the write must be in.</param>
    /// <param name="status">The final state, <see cref="StoredFileWrite.Done"/> or <see cref="StoredFileWrite.Expired"/>.</param>
    /// <param name="resultJson">The response of the target, if any.</param>
    /// <param name="notice">The notice to the requesting agent.</param>
    /// <returns>Whether the write was in <paramref name="fromStatus"/>.</returns>
    public bool FinishFileWrite(string writeId, string fromStatus, string status, string? resultJson, MailMessage notice)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            if (Run("UPDATE file_writes SET status = $status, result_json = $result, finished_at = $now WHERE id = $id AND status = $from",
                    ("$status", status), ("$result", resultJson), ("$now", Now()), ("$id", writeId), ("$from", fromStatus)) != 1)
            {
                return false;
            }

            InsertNotice(notice, SerializeMessage(notice));
            transaction.Commit();
            return true;
        }
    }

    private void InsertFileItem(string writeId, ReviewStage stage, string machine)
    {
        Run("INSERT INTO file_review_items (id, write_id, stage, machine, status, created_at) VALUES ($id, $write, $stage, $machine, 'pending', $now)",
            ("$id", MessageId.New()), ("$write", writeId), ("$stage", ReviewStageText.Format(stage)), ("$machine", machine), ("$now", Now()));
    }

    private (string WriteId, ReviewStage Stage, string Target)? DecideFileItem(string itemId, string userName, string status, string? comment)
    {
        using SqliteCommand command = Command(
            """
            UPDATE file_review_items SET status = $status, comment = $comment, decided_by = $user, decided_at = $now
            WHERE id = $id AND status = 'pending'
                AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = file_review_items.machine AND o.user_name = $user)
            RETURNING write_id, stage, (SELECT target FROM file_writes w WHERE w.id = file_review_items.write_id)
            """,
            ("$status", status), ("$comment", comment), ("$user", userName), ("$now", Now()), ("$id", itemId));
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return (reader.GetString(0), ReviewStageText.Parse(reader.GetString(1)), reader.GetString(2));
    }

    private ReviewOutcome FileDecisionFailure(string itemId, string userName)
    {
        using SqliteCommand command = Command(
            """
            SELECT 1 FROM file_review_items i
            WHERE i.id = $id AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = i.machine AND o.user_name = $user)
            """,
            ("$id", itemId), ("$user", userName));
        return command.ExecuteScalar() is null ? ReviewOutcome.NotFound : ReviewOutcome.AlreadyDecided;
    }

    private static List<ReviewItem> ReadFileItems(SqliteCommand command)
    {
        using SqliteDataReader reader = command.ExecuteReader();
        var items = new List<ReviewItem>();
        while (reader.Read())
        {
            items.Add(new ReviewItem(
                reader.GetString(0),
                ReviewStageText.Parse(reader.GetString(1)),
                reader.GetString(2),
                reader.GetString(3),
                DeserializeMessage(reader.GetString(4)),
                null,
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture))
            {
                WriteId = reader.GetString(8),
            });
        }

        return items;
    }
}
