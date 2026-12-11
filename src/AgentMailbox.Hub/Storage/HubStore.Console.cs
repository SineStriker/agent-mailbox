using System.Globalization;

using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The queries of the console and the administration of users and machines, see <c>docs/Review.md</c> section 8.1.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// The SQL condition that a message <c>m</c> involves a machine that <c>$user</c> owns.
    /// </summary>
    private const string OwnedMessage = """
        (m.sender_machine IN (SELECT machine FROM owners WHERE user_name = $user)
            OR EXISTS (SELECT 1 FROM recipients r WHERE r.message_id = m.id AND r.machine IN (SELECT machine FROM owners WHERE user_name = $user)))
        """;

    /// <summary>
    /// Returns the role of a user, or <see langword="null"/> if the user does not exist.
    /// </summary>
    public string? FindRole(string userName)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT role FROM users WHERE name = $name", ("$name", userName));
            return command.ExecuteScalar() as string;
        }
    }

    /// <summary>
    /// Sets the role of a user.
    /// </summary>
    /// <returns>Whether the user exists.</returns>
    public bool SetRole(string userName, string role)
    {
        if (!UserRole.IsValid(role))
        {
            throw new ArgumentException($"Unknown role '{role}'.", nameof(role));
        }

        lock (_lock)
        {
            return Run("UPDATE users SET role = $role WHERE name = $name", ("$name", userName), ("$role", role)) == 1;
        }
    }

    /// <summary>
    /// Returns the users in ascending order of name.
    /// </summary>
    public IReadOnlyList<StoredUser> ListUserRecords() => ReadUsers("");

    private List<StoredUser> ReadUsers(string condition, params (string Name, string? Value)[] parameters)
    {
        lock (_lock)
        {
            using SqliteCommand command = Command(
                $"SELECT name, role, created_at, display_name, group_name, note, enabled FROM users {condition} ORDER BY name", parameters);
            using SqliteDataReader reader = command.ExecuteReader();
            var users = new List<StoredUser>();
            while (reader.Read())
            {
                users.Add(new StoredUser(
                    reader.GetString(0), reader.GetString(1), ParseTime(reader.GetString(2)),
                    reader.GetString(3), reader.GetString(4), reader.GetString(5), reader.GetInt64(6) != 0));
            }

            return users;
        }
    }

    /// <summary>
    /// Returns the registered machines in ascending order of identifier.
    /// </summary>
    public IReadOnlyList<StoredMachine> ListMachineRecords()
    {
        lock (_lock)
        {
            using SqliteCommand command = Command("SELECT id, created_at FROM machines ORDER BY id");
            using SqliteDataReader reader = command.ExecuteReader();
            var machines = new List<StoredMachine>();
            while (reader.Read())
            {
                machines.Add(new StoredMachine(reader.GetString(0), ParseTime(reader.GetString(1))));
            }

            return machines;
        }
    }

    /// <summary>
    /// Replaces the token of a machine. The previous token stops authenticating immediately.
    /// </summary>
    /// <returns>Whether the machine exists.</returns>
    public bool ReplaceMachineToken(string machineId, string tokenHash)
    {
        lock (_lock)
        {
            return Run("UPDATE machines SET token_hash = $hash WHERE id = $id", ("$id", machineId), ("$hash", tokenHash)) == 1;
        }
    }

    /// <summary>
    /// Returns one page of messages, newest first, and the number of messages that match the filters.
    /// </summary>
    /// <param name="visibleTo">Restricts the result to messages that involve a machine this user owns, or <see langword="null"/> for all messages.</param>
    /// <param name="machine">Restricts the result to messages with this sender or recipient machine, or <see langword="null"/>.</param>
    /// <param name="text">Restricts the result to messages whose subject, body or addresses contain this text, ignoring case, or <see langword="null"/>.</param>
    /// <param name="offset">The number of matching messages to skip.</param>
    /// <param name="limit">The largest number of messages to return.</param>
    public (IReadOnlyList<StoredMessage> Items, int Total) QueryMessages(string? visibleTo, string? machine, string? text, int offset, int limit)
    {
        var conditions = new List<string>();
        var parameters = new List<(string, string?)>();
        if (visibleTo is not null)
        {
            conditions.Add(OwnedMessage);
            parameters.Add(("$user", visibleTo));
        }

        if (machine is not null)
        {
            conditions.Add("(m.sender_machine = $machine OR EXISTS (SELECT 1 FROM recipients r WHERE r.message_id = m.id AND r.machine = $machine))");
            parameters.Add(("$machine", machine));
        }

        string where = conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions);
        lock (_lock)
        {
            var messages = new List<StoredMessage>();
            if (text is null)
            {
                int total = Count($"SELECT COUNT(*) FROM messages m {where}", parameters);
                using SqliteCommand page = Command(
                    $"SELECT m.id, m.json, m.submitted_at FROM messages m {where} ORDER BY m.id DESC LIMIT $limit OFFSET $offset",
                    [.. parameters, ("$limit", Invariant(limit)), ("$offset", Invariant(offset))]);
                using SqliteDataReader rows = page.ExecuteReader();
                while (rows.Read())
                {
                    messages.Add(new StoredMessage(DeserializeMessage(rows.GetString(1)), ParseTime(rows.GetString(2)), ReadRecipients(rows.GetString(0))));
                }

                return (messages, total);
            }

            // The text filter runs on the deserialized message, because the stored JSON escapes non-ASCII characters.
            // Counting the matches therefore reads every message that passes the other filters.
            using SqliteCommand command = Command($"SELECT m.id, m.json, m.submitted_at FROM messages m {where} ORDER BY m.id DESC", [.. parameters]);
            using SqliteDataReader reader = command.ExecuteReader();
            int matches = 0;
            while (reader.Read())
            {
                MailMessage message = DeserializeMessage(reader.GetString(1));
                if (!Matches(message, text))
                {
                    continue;
                }

                if (matches >= offset && messages.Count < limit)
                {
                    messages.Add(new StoredMessage(message, ParseTime(reader.GetString(2)), ReadRecipients(reader.GetString(0))));
                }

                matches++;
            }

            return (messages, matches);
        }
    }

    /// <summary>
    /// Returns a message, or <see langword="null"/> if it does not exist or does not involve a machine that <paramref name="visibleTo"/> owns.
    /// </summary>
    /// <param name="messageId">The message.</param>
    /// <param name="visibleTo">The user whose machines must be involved, or <see langword="null"/> for any message.</param>
    public StoredMessage? FindMessage(string messageId, string? visibleTo)
    {
        lock (_lock)
        {
            using SqliteCommand command = visibleTo is null
                ? Command("SELECT m.json, m.submitted_at FROM messages m WHERE m.id = $id", ("$id", messageId))
                : Command($"SELECT m.json, m.submitted_at FROM messages m WHERE m.id = $id AND {OwnedMessage}", ("$id", messageId), ("$user", visibleTo));
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read()
                ? new StoredMessage(DeserializeMessage(reader.GetString(0)), ParseTime(reader.GetString(1)), ReadRecipients(messageId))
                : null;
        }
    }

    /// <summary>
    /// Returns one page of audit records, newest first, with their identifiers, and the number of records that match the filters.
    /// </summary>
    /// <param name="machine">Restricts the result to records with this source or target machine, or <see langword="null"/>.</param>
    /// <param name="agent">Restricts the result to records of this agent, or <see langword="null"/>.</param>
    /// <param name="operation">Restricts the result to this operation, or <see langword="null"/>.</param>
    /// <param name="offset">The number of matching records to skip.</param>
    /// <param name="limit">The largest number of records to return.</param>
    public (IReadOnlyList<(long Id, FileAuditRecord Record)> Items, int Total) QueryFileAudit(string? machine, string? agent, string? operation, int offset, int limit)
    {
        var conditions = new List<string>();
        var parameters = new List<(string, string?)>();
        if (machine is not null)
        {
            conditions.Add("(source = $machine OR target = $machine)");
            parameters.Add(("$machine", machine));
        }

        if (agent is not null)
        {
            conditions.Add("agent = $agent");
            parameters.Add(("$agent", agent));
        }

        if (operation is not null)
        {
            conditions.Add("operation = $operation");
            parameters.Add(("$operation", operation));
        }

        string where = conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions);
        lock (_lock)
        {
            int total = Count($"SELECT COUNT(*) FROM file_audit {where}", parameters);
            using SqliteCommand command = Command(
                $"SELECT id, at, source, agent, target, root, operation, path, result, sha256, previous_sha256, destination, write_id FROM file_audit {where} ORDER BY id DESC LIMIT $limit OFFSET $offset",
                [.. parameters, ("$limit", Invariant(limit)), ("$offset", Invariant(offset))]);
            using SqliteDataReader reader = command.ExecuteReader();
            var records = new List<(long, FileAuditRecord)>();
            while (reader.Read())
            {
                records.Add((reader.GetInt64(0), new FileAuditRecord(
                    ParseTime(reader.GetString(1)),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.GetString(8),
                    reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10),
                    reader.IsDBNull(11) ? null : reader.GetString(11),
                    reader.IsDBNull(12) ? null : reader.GetString(12))));
            }

            return (records, total);
        }
    }

    private int Count(string sql, List<(string, string?)> parameters)
    {
        using SqliteCommand command = Command(sql, [.. parameters]);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private List<StoredRecipient> ReadRecipients(string messageId)
    {
        using SqliteCommand command = Command(
            "SELECT recipient, machine, status, updated_at FROM recipients WHERE message_id = $id ORDER BY recipient", ("$id", messageId));
        using SqliteDataReader reader = command.ExecuteReader();
        var recipients = new List<StoredRecipient>();
        while (reader.Read())
        {
            recipients.Add(new StoredRecipient(reader.GetString(0), reader.GetString(1), reader.GetString(2), ParseTime(reader.GetString(3))));
        }

        return recipients;
    }

    private static bool Matches(MailMessage message, string text) =>
        message.Subject.Contains(text, StringComparison.OrdinalIgnoreCase)
        || message.Body.Contains(text, StringComparison.OrdinalIgnoreCase)
        || message.From.ToString().Contains(text, StringComparison.OrdinalIgnoreCase)
        || message.To.Concat(message.Cc).Any(address => address.ToString().Contains(text, StringComparison.OrdinalIgnoreCase));

    private static DateTimeOffset ParseTime(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
}
