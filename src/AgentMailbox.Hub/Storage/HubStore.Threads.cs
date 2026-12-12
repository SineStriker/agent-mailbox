using System.Globalization;
using System.Security.Cryptography;

using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The conversations of the console, see <c>docs/Review.md</c> section 8.5.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// The number of colors of the avatar palette of the console.
    /// </summary>
    public const int AvatarColors = 8;

    /// <summary>
    /// The SQL expression of the thread identifier of a message <c>m</c>. The index <c>messages_by_thread</c> is
    /// defined on the same expression, therefore every query of a thread uses this text.
    /// </summary>
    private const string ThreadOf = "json_extract(m.json, '$.thread')";

    private const string ThreadSchema = """
        CREATE INDEX IF NOT EXISTS messages_by_thread ON messages (json_extract(json, '$.thread'));
        CREATE TABLE IF NOT EXISTS threads (
            id TEXT PRIMARY KEY,
            starter TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS avatar_colors (
            address TEXT PRIMARY KEY,
            color INTEGER NOT NULL
        );
        """;

    /// <summary>
    /// Returns one page of conversations that contain a visible message matching the filters, the conversation with the
    /// newest visible message first, and the number of such conversations.
    /// </summary>
    /// <param name="visibleTo">Restricts the result to messages that involve a machine this user owns, or <see langword="null"/> for all messages.</param>
    /// <param name="machine">Lists a conversation if a visible message has this sender or recipient machine, or <see langword="null"/>.</param>
    /// <param name="text">Lists a conversation if a visible message contains this text, see <see cref="QueryMessages"/>, or <see langword="null"/>.</param>
    /// <param name="offset">The number of matching conversations to skip.</param>
    /// <param name="limit">The largest number of conversations to return.</param>
    public (IReadOnlyList<StoredThreadSummary> Items, int Total) QueryThreads(string? visibleTo, string? machine, string? text, int offset, int limit)
    {
        var visible = new List<string>();
        var parameters = new List<(string, string?)>();
        if (visibleTo is not null)
        {
            visible.Add(OwnedMessage);
            parameters.Add(("$user", visibleTo));
        }

        var matching = new List<string>(visible);
        if (machine is not null)
        {
            matching.Add("(m.sender_machine = $machine OR EXISTS (SELECT 1 FROM recipients r WHERE r.message_id = m.id AND r.machine = $machine))");
            parameters.Add(("$machine", machine));
        }

        if (text is not null)
        {
            (string condition, (string Name, string? Value) parameter) = TextCondition(text);
            matching.Add(condition);
            parameters.Add(parameter);
        }

        string matched = $"SELECT DISTINCT {ThreadOf} FROM messages m {Where(matching)}";
        string visibleWhere = Where([.. visible, $"{ThreadOf} IN ({matched})"]);
        lock (_lock)
        {
            int total = Count($"SELECT COUNT(*) FROM ({matched})", parameters);
            using SqliteCommand page = Command(
                $"""
                SELECT {ThreadOf} AS thread, COUNT(*), MIN(m.id), MAX(m.id) FROM messages m {visibleWhere}
                GROUP BY thread ORDER BY MAX(m.id) DESC LIMIT $limit OFFSET $offset
                """,
                [.. parameters, ("$limit", Invariant(limit)), ("$offset", Invariant(offset))]);
            var rows = new List<(string Thread, int Count, string First, string Last)>();
            using (SqliteDataReader reader = page.ExecuteReader())
            {
                while (reader.Read())
                {
                    rows.Add((reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3)));
                }
            }

            var threads = new List<StoredThreadSummary>(rows.Count);
            foreach ((string thread, int count, string first, string last) in rows)
            {
                StoredMessage lastMessage = ReadMessage(last);
                threads.Add(new StoredThreadSummary(
                    thread,
                    ReadMessage(first).Message.Subject,
                    Starter(thread),
                    count,
                    lastMessage,
                    AvatarColor(lastMessage.Message.From.ToString())));
            }

            return (threads, total);
        }
    }

    /// <summary>
    /// Returns the visible messages of a conversation, oldest first, or <see langword="null"/> if none is visible.
    /// </summary>
    /// <param name="threadId">The thread identifier.</param>
    /// <param name="visibleTo">The user whose machines must be involved, or <see langword="null"/> for every message.</param>
    /// <param name="limit">The largest number of messages to return. The newest messages are returned.</param>
    public StoredThread? FindThread(string threadId, string? visibleTo, int limit)
    {
        var parameters = new List<(string, string?)> { ("$thread", threadId) };
        var conditions = new List<string> { $"{ThreadOf} = $thread" };
        if (visibleTo is not null)
        {
            conditions.Add(OwnedMessage);
            parameters.Add(("$user", visibleTo));
        }

        lock (_lock)
        {
            int all = Count($"SELECT COUNT(*) FROM messages m WHERE {ThreadOf} = $thread", parameters);
            int visible = Count($"SELECT COUNT(*) FROM messages m {Where(conditions)}", parameters);
            if (visible == 0)
            {
                return null;
            }

            using SqliteCommand command = Command(
                $"SELECT m.id FROM messages m {Where(conditions)} ORDER BY m.id DESC LIMIT $limit",
                [.. parameters, ("$limit", Invariant(limit))]);
            var ids = new List<string>();
            using (SqliteDataReader reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    ids.Add(reader.GetString(0));
                }
            }

            ids.Reverse();
            List<StoredMessage> messages = [.. ids.Select(ReadMessage)];
            using SqliteCommand first = Command($"SELECT MIN(m.id) FROM messages m {Where(conditions)}", [.. parameters]);
            string subject = ReadMessage((string)first.ExecuteScalar()!).Message.Subject;
            Dictionary<string, int> avatars = messages
                .Select(message => message.Message.From.ToString())
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(address => address, AvatarColor, StringComparer.Ordinal);
            return new StoredThread(threadId, subject, Starter(threadId), avatars, messages, visible - messages.Count, all - visible);
        }
    }

    /// <summary>
    /// Records the starter of the conversation that <paramref name="message"/> starts, and chooses a random avatar color
    /// for its sender if the sender has none.
    /// </summary>
    /// <remarks>The caller holds the lock and a transaction.</remarks>
    private void RecordThreadAndAvatar(MailMessage message)
    {
        if (message.Id == message.Thread)
        {
            Run("INSERT OR IGNORE INTO threads (id, starter) VALUES ($id, $starter)", ("$id", message.Id), ("$starter", message.From.ToString()));
        }

        Run("INSERT OR IGNORE INTO avatar_colors (address, color) VALUES ($address, $color)",
            ("$address", message.From.ToString()), ("$color", RandomNumberGenerator.GetInt32(AvatarColors).ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Removes the starters of the conversations that no longer have a message.
    /// </summary>
    /// <remarks>The caller holds the lock and a transaction.</remarks>
    private void RemoveEmptyThreads() =>
        Run($"DELETE FROM threads WHERE NOT EXISTS (SELECT 1 FROM messages m WHERE {ThreadOf} = threads.id)");

    private string? Starter(string threadId)
    {
        using SqliteCommand command = Command("SELECT starter FROM threads WHERE id = $id", ("$id", threadId));
        return command.ExecuteScalar() as string;
    }

    private int AvatarColor(string address)
    {
        using SqliteCommand command = Command("SELECT color FROM avatar_colors WHERE address = $address", ("$address", address));
        // Every stored sender has a color. The first color is returned if the row is missing, because the value only affects display.
        return command.ExecuteScalar() is long color ? (int)color : 0;
    }

    private StoredMessage ReadMessage(string messageId)
    {
        using SqliteCommand command = Command("SELECT json, submitted_at FROM messages WHERE id = $id", ("$id", messageId));
        using SqliteDataReader reader = command.ExecuteReader();
        reader.Read();
        return new StoredMessage(DeserializeMessage(reader.GetString(0)), ParseTime(reader.GetString(1)), ReadRecipients(messageId));
    }

    private static string Where(List<string> conditions) => conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions);
}

/// <summary>
/// A conversation in the list of conversations.
/// </summary>
/// <param name="Thread">The thread identifier.</param>
/// <param name="Subject">The subject of the oldest visible message.</param>
/// <param name="Starter">The address of the starter, or <see langword="null"/> if it was not recorded.</param>
/// <param name="Messages">The number of visible messages.</param>
/// <param name="Last">The newest visible message.</param>
/// <param name="LastAvatar">The avatar color of the sender of <paramref name="Last"/>.</param>
internal sealed record StoredThreadSummary(string Thread, string Subject, string? Starter, int Messages, StoredMessage Last, int LastAvatar);

/// <summary>
/// The visible messages of a conversation.
/// </summary>
/// <param name="Thread">The thread identifier.</param>
/// <param name="Subject">The subject of the oldest visible message.</param>
/// <param name="Starter">The address of the starter, or <see langword="null"/> if it was not recorded.</param>
/// <param name="Avatars">The avatar color of each sender of <paramref name="Messages"/>.</param>
/// <param name="Messages">The newest visible messages, oldest first.</param>
/// <param name="Omitted">The number of older visible messages that are not returned.</param>
/// <param name="Hidden">The number of messages of the conversation that are not visible.</param>
internal sealed record StoredThread(
    string Thread,
    string Subject,
    string? Starter,
    IReadOnlyDictionary<string, int> Avatars,
    IReadOnlyList<StoredMessage> Messages,
    int Omitted,
    int Hidden);
