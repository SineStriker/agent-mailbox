using System.Globalization;
using System.Text.Json;

using AgentMailbox.Hub.Review;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Review;
using AgentMailbox.Protocol.Serialization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// Persists machines, messages, per-recipient delivery states, accounts, policies, review items and the file audit log of the hub in SQLite.
/// </summary>
/// <remarks>
/// <para>
/// All methods are thread-safe. Operations are serialized by one lock because the hub handles a
/// small number of machines and SQLite permits one writer at a time.
/// </para>
/// <para>
/// The <c>messages</c> table keeps each message as submitted, which identifies a resubmission. The
/// <c>copies</c> table keeps the content that each recipient machine receives, which differs from the
/// submitted message after an owner edits it in review.
/// </para>
/// </remarks>
internal sealed partial class HubStore : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly Lock _lock = new();

    /// <summary>
    /// Opens or creates the database at <paramref name="path"/>.
    /// </summary>
    public HubStore(string path)
    {
        _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        _connection.Open();
        Execute("""
            PRAGMA journal_mode = WAL;
            PRAGMA foreign_keys = ON;
            CREATE TABLE IF NOT EXISTS machines (
                id TEXT PRIMARY KEY,
                token_hash TEXT NOT NULL UNIQUE,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS messages (
                id TEXT PRIMARY KEY,
                sender TEXT NOT NULL,
                sender_machine TEXT NOT NULL,
                json TEXT NOT NULL,
                submitted_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS recipients (
                message_id TEXT NOT NULL REFERENCES messages (id),
                recipient TEXT NOT NULL,
                machine TEXT NOT NULL,
                status TEXT NOT NULL,
                notified_status TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                PRIMARY KEY (message_id, recipient)
            );
            CREATE INDEX IF NOT EXISTS recipients_by_machine ON recipients (machine, status);
            CREATE TABLE IF NOT EXISTS copies (
                message_id TEXT NOT NULL REFERENCES messages (id),
                machine TEXT NOT NULL,
                json TEXT NOT NULL,
                PRIMARY KEY (message_id, machine)
            );
            CREATE TABLE IF NOT EXISTS users (
                name TEXT PRIMARY KEY,
                password_hash TEXT NOT NULL,
                created_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS owners (
                machine TEXT NOT NULL REFERENCES machines (id) ON DELETE CASCADE,
                user_name TEXT NOT NULL REFERENCES users (name) ON DELETE CASCADE,
                PRIMARY KEY (machine, user_name)
            );
            CREATE TABLE IF NOT EXISTS policies (
                machine TEXT PRIMARY KEY REFERENCES machines (id) ON DELETE CASCADE,
                json TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS review_items (
                id TEXT PRIMARY KEY,
                message_id TEXT NOT NULL REFERENCES messages (id),
                stage TEXT NOT NULL,
                machine TEXT NOT NULL,
                status TEXT NOT NULL,
                content_json TEXT NOT NULL,
                edited_json TEXT,
                decided_by TEXT,
                decided_at TEXT,
                comment TEXT,
                created_at TEXT NOT NULL,
                UNIQUE (message_id, stage, machine)
            );
            CREATE INDEX IF NOT EXISTS review_items_by_machine ON review_items (machine, status);
            CREATE TABLE IF NOT EXISTS file_audit (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                at TEXT NOT NULL,
                source TEXT NOT NULL,
                agent TEXT NOT NULL,
                target TEXT NOT NULL,
                root TEXT NOT NULL,
                operation TEXT NOT NULL,
                path TEXT NOT NULL,
                result TEXT NOT NULL,
                sha256 TEXT
            );
            """);

        Execute("""
            CREATE TABLE IF NOT EXISTS file_writes (
                id TEXT PRIMARY KEY,
                source TEXT NOT NULL,
                agent TEXT NOT NULL,
                target TEXT NOT NULL,
                query_json TEXT NOT NULL,
                display_json TEXT NOT NULL,
                status TEXT NOT NULL,
                result_json TEXT,
                created_at TEXT NOT NULL,
                approved_at TEXT,
                finished_at TEXT
            );
            CREATE INDEX IF NOT EXISTS file_writes_by_target ON file_writes (target, status);
            CREATE TABLE IF NOT EXISTS file_review_items (
                id TEXT PRIMARY KEY,
                write_id TEXT NOT NULL REFERENCES file_writes (id),
                stage TEXT NOT NULL,
                machine TEXT NOT NULL,
                status TEXT NOT NULL,
                decided_by TEXT,
                decided_at TEXT,
                comment TEXT,
                created_at TEXT NOT NULL,
                UNIQUE (write_id, stage)
            );
            CREATE INDEX IF NOT EXISTS file_review_items_by_machine ON file_review_items (machine, status);
            CREATE TABLE IF NOT EXISTS machine_info (
                machine TEXT PRIMARY KEY REFERENCES machines (id) ON DELETE CASCADE,
                json TEXT NOT NULL,
                reported_at TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS machine_viewers (
                machine TEXT NOT NULL REFERENCES machines (id) ON DELETE CASCADE,
                viewer TEXT NOT NULL REFERENCES machines (id) ON DELETE CASCADE,
                PRIMARY KEY (machine, viewer)
            );
            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS console_sessions (
                token_sha256 TEXT PRIMARY KEY,
                user TEXT NOT NULL,
                password_hash TEXT NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT,
                last_seen TEXT NOT NULL,
                confirmed_at TEXT NOT NULL,
                client TEXT NOT NULL
            );
            """);

        // A write that was being executed when the hub stopped has an unknown outcome. It is executed
        // again; its operations carry the expected hashes, therefore a repeated write reports a conflict.
        Execute("UPDATE file_writes SET status = 'approved' WHERE status = 'executing'");

        // Databases of milestone M3 lack the columns of write operations.
        if (!Column("file_audit", "previous_sha256"))
        {
            Execute("ALTER TABLE file_audit ADD COLUMN previous_sha256 TEXT; ALTER TABLE file_audit ADD COLUMN destination TEXT;");
        }

        // Databases of milestone M4c lack the reference to the review of a write.
        // Databases before the authorized_keys check lack the fingerprint of machines registered with a key.
        if (!Column("machines", "ssh_key_sha256"))
        {
            Execute("ALTER TABLE machines ADD COLUMN ssh_key_sha256 TEXT;");
        }

        if (!Column("file_audit", "write_id"))
        {
            Execute("ALTER TABLE file_audit ADD COLUMN write_id TEXT;");
        }

        // Databases before the administrator role lack the role column. The earliest user becomes the administrator.
        if (!Column("users", "role"))
        {
            Execute($"""
                ALTER TABLE users ADD COLUMN role TEXT NOT NULL DEFAULT '{UserRole.User}';
                UPDATE users SET role = '{UserRole.Admin}' WHERE rowid = (SELECT rowid FROM users ORDER BY created_at, rowid LIMIT 1);
                """);
        }

        // Databases before the root role lack a root. The earliest administrator, or else the earliest user, becomes the root.
        Execute($"""
            UPDATE users SET role = '{UserRole.Root}'
            WHERE NOT EXISTS (SELECT 1 FROM users WHERE role = '{UserRole.Root}')
              AND rowid = (SELECT rowid FROM users ORDER BY role <> '{UserRole.Admin}', created_at, rowid LIMIT 1);
            """);

        // Databases before user profiles lack the profile columns. Existing users stay enabled.
        if (!Column("users", "enabled"))
        {
            Execute("""
                ALTER TABLE users ADD COLUMN display_name TEXT NOT NULL DEFAULT '';
                ALTER TABLE users ADD COLUMN group_name TEXT NOT NULL DEFAULT '';
                ALTER TABLE users ADD COLUMN note TEXT NOT NULL DEFAULT '';
                ALTER TABLE users ADD COLUMN enabled INTEGER NOT NULL DEFAULT 1;
                """);
        }

        // Databases of milestone M1 keep undelivered recipients in the state submitted without a copy.
        // They passed no review, therefore they are routed with the submitted content.
        Execute("""
            INSERT OR IGNORE INTO copies (message_id, machine, json)
                SELECT DISTINCT r.message_id, r.machine, m.json FROM recipients r JOIN messages m ON m.id = r.message_id
                WHERE r.status = 'submitted';
            UPDATE recipients SET status = 'routed' WHERE status = 'submitted';
            """);

        OpenSearchIndex();
    }

    /// <summary>
    /// Registers a machine.
    /// </summary>
    /// <param name="machineId">The machine identifier.</param>
    /// <param name="tokenHash">The hash of the token of the machine.</param>
    /// <param name="sshKeySha256">The fingerprint of the public key of a machine of the SSH transport, or <see langword="null"/>.</param>
    /// <returns>Whether the machine was added. Returns <see langword="false"/> if the identifier exists.</returns>
    public bool AddMachine(string machineId, string tokenHash, string? sshKeySha256 = null)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "INSERT OR IGNORE INTO machines (id, token_hash, created_at, ssh_key_sha256) VALUES ($id, $hash, $now, $key)",
                ("$id", machineId), ("$hash", tokenHash), ("$now", Now()), ("$key", sshKeySha256));
            return command.ExecuteNonQuery() == 1;
        }
    }

    /// <summary>
    /// Returns every machine with the SHA256 fingerprint of the public key that registered it, or
    /// <see langword="null"/> for a machine registered with a token.
    /// </summary>
    public IReadOnlyDictionary<string, string?> MachineKeys()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT id, ssh_key_sha256 FROM machines ORDER BY id");
            using SqliteDataReader reader = command.ExecuteReader();
            var keys = new SortedDictionary<string, string?>(StringComparer.Ordinal);
            while (reader.Read())
            {
                keys[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
            }

            return keys;
        }
    }

    /// <summary>
    /// Removes a machine. Messages already stored for the machine remain.
    /// </summary>
    /// <returns>Whether the machine existed.</returns>
    public bool RemoveMachine(string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("DELETE FROM machines WHERE id = $id", ("$id", machineId));
            return command.ExecuteNonQuery() == 1;
        }
    }

    /// <summary>
    /// Returns the registered machine identifiers in ascending order.
    /// </summary>
    public IReadOnlyList<string> ListMachines()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT id FROM machines ORDER BY id");
            return ReadStrings(command);
        }
    }

    /// <summary>
    /// Returns the machine that owns the token with hash <paramref name="tokenHash"/>, or <see langword="null"/>.
    /// </summary>
    public string? FindMachineByTokenHash(string tokenHash)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT id FROM machines WHERE token_hash = $hash", ("$hash", tokenHash));
            return command.ExecuteScalar() as string;
        }
    }

    /// <summary>
    /// Returns the identifiers in <paramref name="machineIds"/> that are not registered.
    /// </summary>
    public IReadOnlyList<string> FindUnknownMachines(IEnumerable<string> machineIds)
    {
        lock (_lock)
        {
            var unknown = new List<string>();
            foreach (string id in machineIds.Distinct())
            {
                using SqliteCommand command = Command("SELECT 1 FROM machines WHERE id = $id", ("$id", id));
                if (command.ExecuteScalar() is null)
                {
                    unknown.Add(id);
                }
            }

            return unknown;
        }
    }

    /// <summary>
    /// Stores a submitted message and applies the result of the policy evaluation in one transaction.
    /// </summary>
    /// <param name="message">The submitted message.</param>
    /// <param name="outboundReview">Whether the outbound policy holds the message for review.</param>
    /// <param name="inboundReviewMachines">The recipient machines whose inbound policy holds the message. Ignored if <paramref name="outboundReview"/> is <see langword="true"/>.</param>
    /// <returns>The outcome of the insertion. An existing message is left unchanged.</returns>
    public InsertOutcome InsertMessage(MailMessage message, bool outboundReview, IReadOnlySet<string> inboundReviewMachines)
    {
        string json = SerializeMessage(message);
        lock (_lock)
        {
            using (SqliteCommand existing = Command("SELECT json FROM messages WHERE id = $id", ("$id", message.Id)))
            {
                if (existing.ExecuteScalar() is string stored)
                {
                    return stored == json ? InsertOutcome.AlreadyStored : InsertOutcome.Conflict;
                }
            }

            using SqliteTransaction transaction = _connection.BeginTransaction();
            InsertMessageRows(message, json, "submitted");
            if (outboundReview)
            {
                Run("UPDATE recipients SET status = 'outbound_review' WHERE message_id = $id", ("$id", message.Id));
                InsertReviewItem(message.Id, ReviewStage.Outbound, message.From.Machine, json);
            }
            else
            {
                RouteToMachines(message.Id, json, inboundReviewMachines);
            }

            transaction.Commit();
            return InsertOutcome.Inserted;
        }
    }

    /// <summary>
    /// Returns the copies routed to <paramref name="machineId"/> that its daemon has not acknowledged, oldest first.
    /// </summary>
    public IReadOnlyList<MailMessage> PendingDeliveries(string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                SELECT c.json FROM copies c
                WHERE c.machine = $machine
                    AND EXISTS (SELECT 1 FROM recipients r WHERE r.message_id = c.message_id AND r.machine = c.machine AND r.status = 'routed')
                ORDER BY c.message_id
                """,
                ("$machine", machineId));
            return ReadStrings(command).Select(DeserializeMessage).ToList();
        }
    }

    /// <summary>
    /// Returns the copies of a message whose recipients are routed and not yet acknowledged, with their machines.
    /// </summary>
    public IReadOnlyList<(string Machine, MailMessage Copy)> RoutedCopies(string messageId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                SELECT c.machine, c.json FROM copies c
                WHERE c.message_id = $id
                    AND EXISTS (SELECT 1 FROM recipients r WHERE r.message_id = c.message_id AND r.machine = c.machine AND r.status = 'routed')
                ORDER BY c.machine
                """,
                ("$id", messageId));
            using SqliteDataReader reader = command.ExecuteReader();
            var copies = new List<(string, MailMessage)>();
            while (reader.Read())
            {
                copies.Add((reader.GetString(0), DeserializeMessage(reader.GetString(1))));
            }

            return copies;
        }
    }

    /// <summary>
    /// Changes the state of every recipient of a message on <paramref name="machineId"/> from routed to delivered.
    /// </summary>
    /// <returns>The recipients whose state changed.</returns>
    public IReadOnlyList<AgentAddress> MarkDelivered(string messageId, string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "UPDATE recipients SET status = 'delivered', updated_at = $now WHERE message_id = $id AND machine = $machine AND status = 'routed' RETURNING recipient",
                ("$id", messageId), ("$machine", machineId), ("$now", Now()));
            return ReadStrings(command).Select(AgentAddress.Parse).ToList();
        }
    }

    /// <summary>
    /// Changes the state of <paramref name="recipient"/> for a message to read.
    /// </summary>
    /// <remarks>
    /// Only a routed or delivered message can become read. A daemon therefore cannot move a message out of
    /// review or out of the rejected state by reporting it as read.
    /// </remarks>
    /// <returns>Whether the state changed. Returns <see langword="false"/> if the recipient does not exist or the state does not permit the change.</returns>
    public bool MarkRead(string messageId, AgentAddress recipient)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "UPDATE recipients SET status = 'read', updated_at = $now WHERE message_id = $id AND recipient = $recipient AND status IN ('routed', 'delivered')",
                ("$id", messageId), ("$recipient", recipient.ToString()), ("$now", Now()));
            return command.ExecuteNonQuery() == 1;
        }
    }

    /// <summary>
    /// Returns the delivery states that have changed since they were last reported to the machine that sent the message.
    /// </summary>
    public IReadOnlyList<PendingReceipt> PendingReceipts(string senderMachineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                SELECT r.message_id, r.recipient, r.status FROM recipients r
                JOIN messages m ON m.id = r.message_id
                WHERE m.sender_machine = $machine AND r.status <> r.notified_status
                ORDER BY r.message_id, r.recipient
                """,
                ("$machine", senderMachineId));
            using SqliteDataReader reader = command.ExecuteReader();
            var receipts = new List<PendingReceipt>();
            while (reader.Read())
            {
                receipts.Add(new PendingReceipt(
                    reader.GetString(0),
                    AgentAddress.Parse(reader.GetString(1)),
                    DeliveryStatusText.Parse(reader.GetString(2))));
            }

            return receipts;
        }
    }

    /// <summary>
    /// Records that the sender was informed of <paramref name="status"/> for <paramref name="recipient"/>.
    /// </summary>
    public void MarkNotified(string messageId, AgentAddress recipient, DeliveryStatus status)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "UPDATE recipients SET notified_status = $status WHERE message_id = $id AND recipient = $recipient",
                ("$id", messageId), ("$recipient", recipient.ToString()), ("$status", DeliveryStatusText.Format(status)));
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Returns the machine that sent a message, or <see langword="null"/> if the message does not exist.
    /// </summary>
    public string? FindSenderMachine(string messageId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT sender_machine FROM messages WHERE id = $id", ("$id", messageId));
            return command.ExecuteScalar() as string;
        }
    }

    /// <inheritdoc />
    public void Dispose() => _connection.Dispose();

    private void InsertMessageRows(MailMessage message, string json, string status)
    {
        string now = Now();
        Run("INSERT INTO messages (id, sender, sender_machine, json, submitted_at) VALUES ($id, $sender, $machine, $json, $now)",
            ("$id", message.Id), ("$sender", message.From.ToString()), ("$machine", message.From.Machine), ("$json", json), ("$now", now));
        foreach (AgentAddress recipient in message.AllRecipients())
        {
            Run("INSERT INTO recipients (message_id, recipient, machine, status, notified_status, updated_at) VALUES ($id, $recipient, $machine, $status, 'submitted', $now)",
                ("$id", message.Id), ("$recipient", recipient.ToString()), ("$machine", recipient.Machine), ("$status", status), ("$now", now));
        }

        IndexMessage(message.Id, message);
    }

    private static string SerializeMessage(MailMessage message) =>
        JsonSerializer.Serialize(message, ProtocolJsonContext.Default.MailMessage);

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

    private bool Column(string table, string column)
    {
        using SqliteCommand command = Command("SELECT COUNT(*) FROM pragma_table_info($table) WHERE name = $column", ("$table", table), ("$column", column));
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    private void Execute(string sql)
    {
        using SqliteCommand command = Command(sql);
        command.ExecuteNonQuery();
    }

    private int Run(string sql, params (string Name, string? Value)[] parameters)
    {
        using SqliteCommand command = Command(sql, parameters);
        return command.ExecuteNonQuery();
    }

    private SqliteCommand Command(string sql, params (string Name, string? Value)[] parameters)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, string? value) in parameters)
        {
            command.Parameters.AddWithValue(name, (object?)value ?? DBNull.Value);
        }

        return command;
    }
}
