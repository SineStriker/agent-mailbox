using System.Globalization;
using System.Text;
using System.Text.Json;

using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Daemon.Storage;

/// <summary>
/// Persists the sent and received messages of one machine in SQLite.
/// </summary>
/// <remarks>
/// All methods are thread-safe and serialized by one lock. Outgoing messages keep the state
/// <see cref="DeliveryStatus.Queued"/> until the hub confirms them, therefore a message survives a
/// daemon restart while the hub is unreachable.
/// </remarks>
internal sealed partial class DaemonStore : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly MessageFileExport? _export;
    private readonly Lock _lock = new();

    /// <summary>
    /// Opens or creates the database at <paramref name="path"/>.
    /// </summary>
    /// <param name="path">The path of the database file.</param>
    /// <param name="export">The file export that receives every stored message, or <see langword="null"/> to disable the export.</param>
    public DaemonStore(string path, MessageFileExport? export = null)
    {
        _export = export;
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _connection.Open();
        Execute("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS messages (
                id TEXT PRIMARY KEY,
                thread TEXT NOT NULL,
                json TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS outgoing (
                message_id TEXT PRIMARY KEY REFERENCES messages (id),
                agent TEXT NOT NULL,
                status TEXT NOT NULL,
                error TEXT
            );
            CREATE TABLE IF NOT EXISTS receipts (
                message_id TEXT NOT NULL REFERENCES messages (id),
                recipient TEXT NOT NULL,
                status TEXT NOT NULL,
                PRIMARY KEY (message_id, recipient)
            );
            CREATE TABLE IF NOT EXISTS inbox (
                message_id TEXT NOT NULL REFERENCES messages (id),
                agent TEXT NOT NULL,
                read INTEGER NOT NULL DEFAULT 0,
                read_acked INTEGER NOT NULL DEFAULT 0,
                received_at TEXT NOT NULL,
                PRIMARY KEY (message_id, agent)
            );
            CREATE TABLE IF NOT EXISTS wake (
                agent TEXT PRIMARY KEY,
                arguments TEXT NOT NULL,
                working_directory TEXT NOT NULL,
                registered_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS agents (
                agent TEXT PRIMARY KEY,
                harness TEXT,
                harness_version TEXT,
                model TEXT,
                description TEXT,
                workdir TEXT,
                session TEXT,
                registered_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            """);
    }

    /// <summary>
    /// Stores an outgoing message with the state <see cref="DeliveryStatus.Queued"/>.
    /// </summary>
    public void QueueOutgoing(MailMessage message)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            InsertMessage(message);
            Run("INSERT INTO outgoing (message_id, agent, status) VALUES ($id, $agent, 'queued')",
                ("$id", message.Id), ("$agent", message.From.Agent));
            foreach (AgentAddress recipient in message.AllRecipients())
            {
                Run("INSERT INTO receipts (message_id, recipient, status) VALUES ($id, $recipient, 'queued')",
                    ("$id", message.Id), ("$recipient", recipient.ToString()));
            }

            transaction.Commit();
            _export?.WriteOutgoing(message, OutgoingFolder.Queued);
        }
    }

    /// <summary>
    /// Returns the outgoing messages not yet confirmed by the hub, oldest first.
    /// </summary>
    public IReadOnlyList<MailMessage> QueuedOutgoing()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT m.json FROM messages m JOIN outgoing o ON o.message_id = m.id WHERE o.status = 'queued' ORDER BY m.id");
            return ReadStrings(command).Select(DeserializeMessage).ToList();
        }
    }

    /// <summary>
    /// Returns the number of outgoing messages not yet confirmed by the hub.
    /// </summary>
    public int QueuedCount()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT COUNT(*) FROM outgoing WHERE status = 'queued'");
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Records that the hub stored an outgoing message.
    /// </summary>
    public void MarkSubmitted(string messageId)
    {
        lock (_lock)
        {
            int changed = Run("UPDATE outgoing SET status = 'submitted' WHERE message_id = $id AND status = 'queued'", ("$id", messageId));
            Run("UPDATE receipts SET status = 'submitted' WHERE message_id = $id AND status = 'queued'", ("$id", messageId));
            if (changed > 0)
            {
                ExportOutgoing(messageId, OutgoingFolder.Sent);
            }
        }
    }

    /// <summary>
    /// Records that the hub rejected an outgoing message.
    /// </summary>
    public void MarkFailed(string messageId, string error)
    {
        lock (_lock)
        {
            int changed = Run("UPDATE outgoing SET status = 'failed', error = $error WHERE message_id = $id", ("$id", messageId), ("$error", error));
            Run("UPDATE receipts SET status = 'failed' WHERE message_id = $id", ("$id", messageId));
            if (changed > 0)
            {
                ExportOutgoing(messageId, OutgoingFolder.Rejected);
            }
        }
    }

    /// <summary>
    /// Records the delivery state of an outgoing message for one recipient, as reported by the hub.
    /// </summary>
    public void UpdateReceipt(string messageId, AgentAddress recipient, DeliveryStatus status)
    {
        lock (_lock)
        {
            Run("UPDATE receipts SET status = $status WHERE message_id = $id AND recipient = $recipient",
                ("$id", messageId), ("$recipient", recipient.ToString()), ("$status", DeliveryStatusText.Format(status)));
        }
    }

    /// <summary>
    /// Stores a received message in the inbox of each agent in <paramref name="agents"/>.
    /// </summary>
    /// <returns>The agents whose inbox received an entry. The list is empty for a repeated delivery.</returns>
    public IReadOnlyList<string> StoreIncoming(MailMessage message, IEnumerable<string> agents)
    {
        lock (_lock)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            using (SqliteCommand exists = Command("SELECT 1 FROM messages WHERE id = $id", ("$id", message.Id)))
            {
                if (exists.ExecuteScalar() is null)
                {
                    InsertMessage(message);
                }
            }

            var added = new List<string>();
            foreach (string agent in agents.Distinct())
            {
                if (Run("INSERT OR IGNORE INTO inbox (message_id, agent, received_at) VALUES ($id, $agent, $now)",
                    ("$id", message.Id), ("$agent", agent), ("$now", Now())) > 0)
                {
                    added.Add(agent);
                }
            }

            transaction.Commit();
            foreach (string agent in added)
            {
                _export?.WriteInbox(message, agent);
            }

            return added;
        }
    }

    /// <summary>
    /// Returns the inbox of <paramref name="agent"/>, oldest first.
    /// </summary>
    public IReadOnlyList<InboxEntry> Inbox(string agent, bool includeRead)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                $"SELECT m.json, i.read FROM inbox i JOIN messages m ON m.id = i.message_id WHERE i.agent = $agent {(includeRead ? "" : "AND i.read = 0")} ORDER BY m.id",
                ("$agent", agent));
            using SqliteDataReader reader = command.ExecuteReader();
            var entries = new List<InboxEntry>();
            while (reader.Read())
            {
                MailMessage message = DeserializeMessage(reader.GetString(0));
                entries.Add(new InboxEntry(message.Id, message.From, message.Kind, message.Subject, message.CreatedAt, reader.GetInt64(1) != 0));
            }

            return entries;
        }
    }

    /// <summary>
    /// Returns a message that <paramref name="agent"/> received or sent, and marks a received message as read.
    /// </summary>
    /// <returns>The message and whether this call marked it as read, or <see langword="null"/> if the agent neither received nor sent the message.</returns>
    public (MailMessage Message, bool NewlyRead)? Read(string agent, string messageId)
    {
        lock (_lock)
        {
            int newlyRead = Run("UPDATE inbox SET read = 1 WHERE message_id = $id AND agent = $agent AND read = 0",
                ("$id", messageId), ("$agent", agent));
            using SqliteCommand command = Command(
                """
                SELECT m.json FROM messages m WHERE m.id = $id AND (
                    EXISTS (SELECT 1 FROM inbox i WHERE i.message_id = m.id AND i.agent = $agent) OR
                    EXISTS (SELECT 1 FROM outgoing o WHERE o.message_id = m.id AND o.agent = $agent))
                """,
                ("$id", messageId), ("$agent", agent));
            return command.ExecuteScalar() is string json ? (DeserializeMessage(json), newlyRead > 0) : null;
        }
    }

    /// <summary>
    /// Returns the read inbox entries whose read state has not been reported to the hub.
    /// </summary>
    public IReadOnlyList<(string MessageId, string Agent)> UnreportedReads()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT message_id, agent FROM inbox WHERE read = 1 AND read_acked = 0 ORDER BY message_id");
            using SqliteDataReader reader = command.ExecuteReader();
            var reads = new List<(string, string)>();
            while (reader.Read())
            {
                reads.Add((reader.GetString(0), reader.GetString(1)));
            }

            return reads;
        }
    }

    /// <summary>
    /// Records that the read state of an inbox entry was reported to the hub.
    /// </summary>
    public void MarkReadReported(string messageId, string agent)
    {
        lock (_lock)
        {
            Run("UPDATE inbox SET read_acked = 1 WHERE message_id = $id AND agent = $agent", ("$id", messageId), ("$agent", agent));
        }
    }

    /// <summary>
    /// Returns the thread of a stored message, or <see langword="null"/> if the message is unknown.
    /// </summary>
    public string? FindThread(string messageId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT thread FROM messages WHERE id = $id", ("$id", messageId));
            return command.ExecuteScalar() as string;
        }
    }

    /// <summary>
    /// The largest total size of the bodies that <see cref="Thread"/> returns, in UTF-8 bytes. It leaves room
    /// for the other fields within <see cref="ProtocolConstants.MaxFrameBytes"/>.
    /// </summary>
    internal const int MaxThreadBodyBytes = 3 * 1024 * 1024;

    /// <summary>
    /// Returns the messages of thread <paramref name="thread"/> that <paramref name="agent"/> received or sent, oldest first,
    /// and marks the returned received messages as read.
    /// </summary>
    /// <remarks>
    /// At most <paramref name="limit"/> of the newest messages are returned, and their bodies together do not exceed
    /// <see cref="MaxThreadBodyBytes"/>. The newest message is always returned.
    /// </remarks>
    /// <returns>The messages, the number of older messages not returned, and the identifiers of the messages that this call marked as read.</returns>
    public (IReadOnlyList<ThreadEntry> Messages, int Omitted, IReadOnlyList<string> NewlyRead) Thread(string agent, string thread, int limit)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                SELECT m.json, EXISTS (SELECT 1 FROM outgoing o WHERE o.message_id = m.id AND o.agent = $agent),
                       (SELECT i.read FROM inbox i WHERE i.message_id = m.id AND i.agent = $agent)
                FROM messages m WHERE m.thread = $thread AND (
                    EXISTS (SELECT 1 FROM inbox i WHERE i.message_id = m.id AND i.agent = $agent) OR
                    EXISTS (SELECT 1 FROM outgoing o WHERE o.message_id = m.id AND o.agent = $agent))
                ORDER BY m.id DESC
                """,
                ("$agent", agent), ("$thread", thread));
            var rows = new List<(MailMessage Message, bool Sent, bool Unread)>();
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    rows.Add((DeserializeMessage(reader.GetString(0)), reader.GetInt64(1) != 0, !reader.IsDBNull(2) && reader.GetInt64(2) == 0));
                }
            }

            var selected = new List<(MailMessage Message, bool Sent, bool Unread)>();
            long bytes = 0;
            foreach ((MailMessage Message, bool Sent, bool Unread) row in rows)
            {
                bytes += Encoding.UTF8.GetByteCount(row.Message.Body);
                if (selected.Count == limit || (selected.Count > 0 && bytes > MaxThreadBodyBytes))
                {
                    break;
                }

                selected.Add(row);
            }

            var newlyRead = new List<string>();
            foreach ((MailMessage message, _, bool unread) in selected.Where(r => r.Unread))
            {
                Run("UPDATE inbox SET read = 1 WHERE message_id = $id AND agent = $agent AND read = 0", ("$id", message.Id), ("$agent", agent));
                newlyRead.Add(message.Id);
            }

            selected.Reverse();
            return ([.. selected.Select(r => new ThreadEntry(r.Message, r.Sent))], rows.Count - selected.Count, newlyRead);
        }
    }

    /// <summary>
    /// Returns the messages sent by <paramref name="agent"/>, newest first.
    /// </summary>
    public IReadOnlyList<SentEntry> Sent(string agent, int limit)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "SELECT m.json, o.status, o.error FROM outgoing o JOIN messages m ON m.id = o.message_id WHERE o.agent = $agent ORDER BY m.id DESC LIMIT $limit",
                ("$agent", agent), ("$limit", limit));
            var rows = new List<(MailMessage Message, DeliveryStatus Status, string? Error)>();
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    rows.Add((DeserializeMessage(reader.GetString(0)), DeliveryStatusText.Parse(reader.GetString(1)), reader.IsDBNull(2) ? null : reader.GetString(2)));
                }
            }

            return rows.Select(row => new SentEntry(row.Message.Id, row.Message.Subject, row.Message.CreatedAt, row.Status, Receipts(row.Message.Id), row.Error)).ToList();
        }
    }

    /// <summary>
    /// Writes the exported file of every stored message whose file is missing.
    /// </summary>
    /// <remarks>
    /// The daemon calls this method at startup because a crash between a database commit and the
    /// export leaves the file missing.
    /// </remarks>
    public void ExportMissing()
    {
        if (_export is null)
        {
            return;
        }

        lock (_lock)
        {
            using (SqliteCommand command = Command("SELECT m.json, o.status FROM outgoing o JOIN messages m ON m.id = o.message_id"))
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    _export.WriteOutgoing(DeserializeMessage(reader.GetString(0)), FolderOf(reader.GetString(1)), onlyIfMissing: true);
                }
            }

            using (SqliteCommand command = Command("SELECT m.json, i.agent FROM inbox i JOIN messages m ON m.id = i.message_id"))
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    _export.WriteInbox(DeserializeMessage(reader.GetString(0)), reader.GetString(1), onlyIfMissing: true);
                }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();

    private static OutgoingFolder FolderOf(string status) => DeliveryStatusText.Parse(status) switch
    {
        DeliveryStatus.Queued => OutgoingFolder.Queued,
        DeliveryStatus.Failed => OutgoingFolder.Rejected,
        _ => OutgoingFolder.Sent,
    };

    private void ExportOutgoing(string messageId, OutgoingFolder folder)
    {
        if (_export is null)
        {
            return;
        }

        using SqliteCommand command = Command("SELECT json FROM messages WHERE id = $id", ("$id", messageId));
        if (command.ExecuteScalar() is string json)
        {
            _export.WriteOutgoing(DeserializeMessage(json), folder);
        }
    }

    private List<RecipientStatus> Receipts(string messageId)
    {
        using SqliteCommand command = Command("SELECT recipient, status FROM receipts WHERE message_id = $id ORDER BY recipient", ("$id", messageId));
        using SqliteDataReader reader = command.ExecuteReader();
        var receipts = new List<RecipientStatus>();
        while (reader.Read())
        {
            receipts.Add(new RecipientStatus(AgentAddress.Parse(reader.GetString(0)), DeliveryStatusText.Parse(reader.GetString(1))));
        }

        return receipts;
    }

    private void InsertMessage(MailMessage message)
    {
        Run("INSERT INTO messages (id, thread, json, created_at) VALUES ($id, $thread, $json, $created)",
            ("$id", message.Id),
            ("$thread", message.Thread),
            ("$json", JsonSerializer.Serialize(message, ProtocolJsonContext.Default.MailMessage)),
            ("$created", message.CreatedAt.ToString("O", CultureInfo.InvariantCulture)));
    }

    private static MailMessage DeserializeMessage(string json) =>
        JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.MailMessage)
            ?? throw new InvalidDataException("A stored message is null.");

    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static List<string> ReadStrings(SqliteCommand command)
    {
        using SqliteDataReader reader = command.ExecuteReader();
        var values = new List<string>();
        while (reader.Read())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private void Execute(string sql)
    {
        using SqliteCommand command = Command(sql);
        command.ExecuteNonQuery();
    }

    private int Run(string sql, params (string Name, object? Value)[] parameters)
    {
        using SqliteCommand command = Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(string sql, params (string Name, object? Value)[] parameters)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        return command;
    }
}
