using System.Globalization;

using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The review queue of the hub store.
/// </summary>
/// <remarks>
/// Every decision is a conditional update of an item that is still pending and belongs to a machine
/// that the deciding user owns. Two concurrent decisions on one item therefore cannot both take effect,
/// and a user who does not own the machine cannot decide its items even if the caller omits a check.
/// </remarks>
internal sealed partial class HubStore
{
    private const string ItemColumns = "id, stage, machine, status, content_json, edited_json, decided_by, comment, created_at";

    /// <summary>
    /// Returns the pending items of the machines that <paramref name="userName"/> owns, oldest first.
    /// </summary>
    public IReadOnlyList<ReviewItem> PendingReviewItems(string userName)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                $"""
                SELECT {ItemColumns} FROM review_items i
                WHERE i.status = 'pending'
                    AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = i.machine AND o.user_name = $user)
                ORDER BY i.id
                """,
                ("$user", userName));
            List<ReviewItem> items = ReadItems(command);
            using SqliteCommand files = Command(
                $"""
                SELECT {FileItemColumns} FROM file_review_items i JOIN file_writes w ON w.id = i.write_id
                WHERE i.status = 'pending'
                    AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = i.machine AND o.user_name = $user)
                ORDER BY i.id
                """,
                ("$user", userName));
            items.AddRange(ReadFileItems(files));
            return items.OrderBy(item => item.Id, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>
    /// Returns the number of pending message and file review items of each machine that has any.
    /// </summary>
    public IReadOnlyDictionary<string, int> PendingReviewCounts()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                SELECT machine, COUNT(*) FROM (
                    SELECT machine FROM review_items WHERE status = 'pending'
                    UNION ALL
                    SELECT machine FROM file_review_items WHERE status = 'pending')
                GROUP BY machine
                """);
            using SqliteDataReader reader = command.ExecuteReader();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            while (reader.Read())
            {
                counts[reader.GetString(0)] = reader.GetInt32(1);
            }

            return counts;
        }
    }

    /// <summary>
    /// Returns an item of a machine that <paramref name="userName"/> owns, or <see langword="null"/>.
    /// </summary>
    public ReviewItem? FindReviewItem(string itemId, string userName)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                $"""
                SELECT {ItemColumns} FROM review_items i
                WHERE i.id = $id AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = i.machine AND o.user_name = $user)
                """,
                ("$id", itemId), ("$user", userName));
            if (ReadItems(command).SingleOrDefault() is { } item)
            {
                return item;
            }

            using SqliteCommand files = Command(
                $"""
                SELECT {FileItemColumns} FROM file_review_items i JOIN file_writes w ON w.id = i.write_id
                WHERE i.id = $id AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = i.machine AND o.user_name = $user)
                """,
                ("$id", itemId), ("$user", userName));
            return ReadFileItems(files).SingleOrDefault();
        }
    }

    /// <summary>
    /// Returns the items of a message in creation order, regardless of ownership. The hub administrator and tests use this method.
    /// </summary>
    public IReadOnlyList<ReviewItem> ReviewItemsOfMessage(string messageId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                $"SELECT {ItemColumns} FROM review_items i WHERE i.message_id = $id ORDER BY i.id", ("$id", messageId));
            return ReadItems(command);
        }
    }

    /// <summary>
    /// Approves a pending item and moves the recipients in its scope to the next state.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="userName">The deciding user. The user must own the machine of the item.</param>
    /// <param name="edited">The edited message, or <see langword="null"/> to approve the content as presented.</param>
    /// <param name="inboundReviewMachines">For an outbound item, the recipient machines whose inbound policy holds the message.</param>
    /// <returns><see cref="ReviewOutcome.Done"/>, <see cref="ReviewOutcome.NotFound"/> or <see cref="ReviewOutcome.AlreadyDecided"/>.</returns>
    public ReviewOutcome ApproveReviewItem(string itemId, string userName, MailMessage? edited, IReadOnlySet<string> inboundReviewMachines)
    {
        string? editedJson = edited is null ? null : SerializeMessage(edited);
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            (string MessageId, ReviewStage Stage, string Machine, string Content)? item =
                Decide(itemId, userName, ReviewItem.Approved, editedJson, comment: null);
            if (item is not { } decided)
            {
                return DecisionFailure(itemId, userName);
            }

            string json = editedJson ?? decided.Content;
            if (decided.Stage == ReviewStage.Outbound)
            {
                RouteToMachines(decided.MessageId, json, inboundReviewMachines);
            }
            else
            {
                Run("UPDATE copies SET json = $json WHERE message_id = $id AND machine = $machine",
                    ("$json", json), ("$id", decided.MessageId), ("$machine", decided.Machine));
                Run("UPDATE recipients SET status = 'routed', updated_at = $now WHERE message_id = $id AND machine = $machine AND status = 'inbound_review'",
                    ("$id", decided.MessageId), ("$machine", decided.Machine), ("$now", Now()));
            }

            transaction.Commit();
            return ReviewOutcome.Done;
        }
    }

    /// <summary>
    /// Rejects a pending item, marks the recipients in its scope as rejected and stores the rejection notice.
    /// </summary>
    /// <param name="itemId">The item.</param>
    /// <param name="userName">The deciding user. The user must own the machine of the item.</param>
    /// <param name="comment">The rejection comment.</param>
    /// <param name="notice">The notice to route to the sender, see <see cref="RejectionNotice"/>.</param>
    /// <returns><see cref="ReviewOutcome.Done"/>, <see cref="ReviewOutcome.NotFound"/> or <see cref="ReviewOutcome.AlreadyDecided"/>.</returns>
    public ReviewOutcome RejectReviewItem(string itemId, string userName, string comment, MailMessage notice)
    {
        string noticeJson = SerializeMessage(notice);
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            (string MessageId, ReviewStage Stage, string Machine, string Content)? item =
                Decide(itemId, userName, ReviewItem.Rejected, editedJson: null, comment);
            if (item is not { } decided)
            {
                return DecisionFailure(itemId, userName);
            }

            if (decided.Stage == ReviewStage.Outbound)
            {
                Run("UPDATE recipients SET status = 'rejected', updated_at = $now WHERE message_id = $id AND status = 'outbound_review'",
                    ("$id", decided.MessageId), ("$now", Now()));
            }
            else
            {
                Run("UPDATE recipients SET status = 'rejected', updated_at = $now WHERE message_id = $id AND machine = $machine AND status = 'inbound_review'",
                    ("$id", decided.MessageId), ("$machine", decided.Machine), ("$now", Now()));
            }

            InsertNotice(notice, noticeJson);

            transaction.Commit();
            return ReviewOutcome.Done;
        }
    }

    /// <summary>
    /// Creates copies for the recipient machines of a message that leaves the outbound stage and sets
    /// their recipients to inbound review or routed.
    /// </summary>
    /// <remarks>
    /// The caller holds the lock and a transaction. Only recipients in the state submitted or outbound review are affected.
    /// </remarks>
    /// <summary>
    /// Stores a notice of the hub as routed. A notice passes no review: it originates from the hub and carries only the decision of an owner or an outcome.
    /// </summary>
    private void InsertNotice(MailMessage notice, string noticeJson)
    {
        InsertMessageRows(notice, noticeJson, "routed");
        foreach (string machine in notice.AllRecipients().Select(r => r.Machine).Distinct())
        {
            Run("INSERT INTO copies (message_id, machine, json) VALUES ($id, $machine, $json)",
                ("$id", notice.Id), ("$machine", machine), ("$json", noticeJson));
        }
    }

    private void RouteToMachines(string messageId, string json, IReadOnlySet<string> inboundReviewMachines)
    {
        List<string> machines;
        using (SqliteCommand command = Command(
            "SELECT DISTINCT machine FROM recipients WHERE message_id = $id AND status IN ('submitted', 'outbound_review') ORDER BY machine",
            ("$id", messageId)))
        {
            machines = ReadStrings(command);
        }

        string now = Now();
        foreach (string machine in machines)
        {
            Run("INSERT OR REPLACE INTO copies (message_id, machine, json) VALUES ($id, $machine, $json)",
                ("$id", messageId), ("$machine", machine), ("$json", json));
            bool review = inboundReviewMachines.Contains(machine);
            Run("UPDATE recipients SET status = $status, updated_at = $now WHERE message_id = $id AND machine = $machine AND status IN ('submitted', 'outbound_review')",
                ("$status", review ? "inbound_review" : "routed"), ("$now", now), ("$id", messageId), ("$machine", machine));
            if (review)
            {
                InsertReviewItem(messageId, ReviewStage.Inbound, machine, json);
            }
        }
    }

    private void InsertReviewItem(string messageId, ReviewStage stage, string machine, string contentJson)
    {
        Run("INSERT INTO review_items (id, message_id, stage, machine, status, content_json, created_at) VALUES ($id, $message, $stage, $machine, 'pending', $content, $now)",
            ("$id", MessageId.New()), ("$message", messageId), ("$stage", ReviewStageText.Format(stage)),
            ("$machine", machine), ("$content", contentJson), ("$now", Now()));
    }

    private (string MessageId, ReviewStage Stage, string Machine, string Content)? Decide(
        string itemId, string userName, string status, string? editedJson, string? comment)
    {
        using SqliteCommand command = Command(
            """
            UPDATE review_items SET status = $status, edited_json = $edited, comment = $comment, decided_by = $user, decided_at = $now
            WHERE id = $id AND status = 'pending'
                AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = review_items.machine AND o.user_name = $user)
            RETURNING message_id, stage, machine, content_json
            """,
            ("$status", status), ("$edited", editedJson), ("$comment", comment), ("$user", userName), ("$now", Now()), ("$id", itemId));
        using SqliteDataReader reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return (reader.GetString(0), ReviewStageText.Parse(reader.GetString(1)), reader.GetString(2), reader.GetString(3));
    }

    private ReviewOutcome DecisionFailure(string itemId, string userName)
    {
        using SqliteCommand command = Command(
            """
            SELECT 1 FROM review_items i
            WHERE i.id = $id AND EXISTS (SELECT 1 FROM owners o WHERE o.machine = i.machine AND o.user_name = $user)
            """,
            ("$id", itemId), ("$user", userName));
        return command.ExecuteScalar() is null ? ReviewOutcome.NotFound : ReviewOutcome.AlreadyDecided;
    }

    private static List<ReviewItem> ReadItems(SqliteCommand command)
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
                reader.IsDBNull(5) ? null : DeserializeMessage(reader.GetString(5)),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture)));
        }

        return items;
    }
}
