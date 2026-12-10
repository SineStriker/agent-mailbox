using System.Globalization;
using System.Text.Json;

using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;
using AgentMailbox.Protocol.Serialization;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// Persists machines, messages and per-recipient delivery states of the hub in SQLite.
/// </summary>
/// <remarks>
/// All methods are thread-safe. Operations are serialized by one lock because the hub handles a
/// small number of machines and SQLite permits one writer at a time.
/// </remarks>
internal sealed class HubStore : IDisposable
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
            """);
    }

    /// <summary>
    /// Registers a machine.
    /// </summary>
    /// <returns>Whether the machine was added. Returns <see langword="false"/> if the identifier exists.</returns>
    public bool AddMachine(string machineId, string tokenHash)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "INSERT OR IGNORE INTO machines (id, token_hash, created_at) VALUES ($id, $hash, $now)",
                ("$id", machineId), ("$hash", tokenHash), ("$now", Now()));
            return command.ExecuteNonQuery() == 1;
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
    /// Stores a submitted message with the state <see cref="DeliveryStatus.Submitted"/> for every recipient.
    /// </summary>
    /// <returns>The outcome of the insertion.</returns>
    public InsertOutcome InsertMessage(MailMessage message)
    {
        string json = JsonSerializer.Serialize(message, ProtocolJsonContext.Default.MailMessage);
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
            string now = Now();
            using (SqliteCommand insert = Command(
                "INSERT INTO messages (id, sender, sender_machine, json, submitted_at) VALUES ($id, $sender, $machine, $json, $now)",
                ("$id", message.Id), ("$sender", message.From.ToString()), ("$machine", message.From.Machine), ("$json", json), ("$now", now)))
            {
                insert.ExecuteNonQuery();
            }

            foreach (AgentAddress recipient in message.AllRecipients())
            {
                using SqliteCommand insert = Command(
                    "INSERT INTO recipients (message_id, recipient, machine, status, notified_status, updated_at) VALUES ($id, $recipient, $machine, 'submitted', 'submitted', $now)",
                    ("$id", message.Id), ("$recipient", recipient.ToString()), ("$machine", recipient.Machine), ("$now", now));
                insert.ExecuteNonQuery();
            }

            transaction.Commit();
            return InsertOutcome.Inserted;
        }
    }

    /// <summary>
    /// Returns the messages that have at least one recipient on <paramref name="machineId"/> in the state <see cref="DeliveryStatus.Submitted"/>, oldest first.
    /// </summary>
    public IReadOnlyList<MailMessage> PendingDeliveries(string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                """
                SELECT m.json FROM messages m
                WHERE m.id IN (SELECT message_id FROM recipients WHERE machine = $machine AND status = 'submitted')
                ORDER BY m.id
                """,
                ("$machine", machineId));
            return ReadStrings(command).Select(DeserializeMessage).ToList();
        }
    }

    /// <summary>
    /// Changes the state of every recipient of a message on <paramref name="machineId"/> from submitted to delivered.
    /// </summary>
    /// <returns>The recipients whose state changed.</returns>
    public IReadOnlyList<AgentAddress> MarkDelivered(string messageId, string machineId)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "UPDATE recipients SET status = 'delivered', updated_at = $now WHERE message_id = $id AND machine = $machine AND status = 'submitted' RETURNING recipient",
                ("$id", messageId), ("$machine", machineId), ("$now", Now()));
            return ReadStrings(command).Select(AgentAddress.Parse).ToList();
        }
    }

    /// <summary>
    /// Changes the state of <paramref name="recipient"/> for a message to read.
    /// </summary>
    /// <returns>Whether the state changed. Returns <see langword="false"/> if the recipient does not exist or already read the message.</returns>
    public bool MarkRead(string messageId, AgentAddress recipient)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                "UPDATE recipients SET status = 'read', updated_at = $now WHERE message_id = $id AND recipient = $recipient AND status <> 'read'",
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

    private SqliteCommand Command(string sql, params (string Name, string Value)[] parameters)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, string value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }
}
