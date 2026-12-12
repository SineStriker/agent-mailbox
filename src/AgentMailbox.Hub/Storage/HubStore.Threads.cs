using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The conversations of the console, see <c>docs/Review.md</c> section 8.5.
/// </summary>
internal sealed partial class HubStore
{
    /// <summary>
    /// The SQL expression of the thread identifier of a message <c>m</c>. The index <c>messages_by_thread</c> is
    /// defined on the same expression followed by the message identifier, therefore every query of a thread uses this
    /// text and reads the messages of a thread in order from the index.
    /// </summary>
    private const string ThreadOf = "json_extract(m.json, '$.thread')";

    private const string ThreadSchema = """
        CREATE INDEX IF NOT EXISTS messages_by_thread ON messages (json_extract(json, '$.thread'), id);
        CREATE TABLE IF NOT EXISTS threads (
            id TEXT PRIMARY KEY,
            starter TEXT NOT NULL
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
                    Appearance(lastMessage.Message.From.ToString())));
            }

            return (threads, total);
        }
    }

    /// <summary>
    /// Returns one page of the visible messages of a conversation, oldest first, or <see langword="null"/> if no message
    /// is visible or <paramref name="at"/> is not a visible message of the conversation.
    /// </summary>
    /// <param name="threadId">The thread identifier.</param>
    /// <param name="visibleTo">The user whose machines must be involved, or <see langword="null"/> for every message.</param>
    /// <param name="offset">The number of older visible messages to skip, or <see langword="null"/> for the last page.</param>
    /// <param name="limit">The size of a page.</param>
    /// <param name="at">A message of the page to return, or <see langword="null"/>. Takes precedence over <paramref name="offset"/>.</param>
    public StoredThread? FindThread(string threadId, string? visibleTo, int? offset, int limit, string? at = null)
    {
        var parameters = new List<(string, string?)> { ("$thread", threadId) };
        var visibility = new List<string>();
        if (visibleTo is not null)
        {
            visibility.Add(OwnedMessage);
            parameters.Add(("$user", visibleTo));
        }

        string where = Where([$"{ThreadOf} = $thread", .. visibility]);
        lock (_lock)
        {
            int all = Count($"SELECT COUNT(*) FROM messages m WHERE {ThreadOf} = $thread", parameters);
            int total = Count($"SELECT COUNT(*) FROM messages m {where}", parameters);
            if (total == 0)
            {
                return null;
            }

            int skip;
            if (at is not null)
            {
                List<(string, string?)> withAt = [.. parameters, ("$at", at)];
                if (Count($"SELECT COUNT(*) FROM messages m {where} AND m.id = $at", withAt) == 0)
                {
                    return null;
                }

                skip = Count($"SELECT COUNT(*) FROM messages m {where} AND m.id < $at", withAt) / limit * limit;
            }
            else
            {
                skip = offset ?? (total - 1) / limit * limit;
            }

            List<string> ids = Ids($"SELECT m.id FROM messages m {where} ORDER BY m.id LIMIT $limit OFFSET $offset",
                [.. parameters, ("$limit", Invariant(limit)), ("$offset", Invariant(skip))]);
            List<StoredMessage> messages = [.. ids.Select(ReadMessage)];
            StoredMessage? previous = skip > 0 && skip <= total
                ? Ids($"SELECT m.id FROM messages m {where} ORDER BY m.id LIMIT 1 OFFSET $offset", [.. parameters, ("$offset", Invariant(skip - 1))])
                    .Select(ReadMessage).SingleOrDefault()
                : null;

            var onPage = new HashSet<string>(ids, StringComparer.Ordinal);
            var originals = new List<StoredMessage>();
            foreach (string original in messages.Select(m => m.Message.InReplyTo).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (!onPage.Contains(original)
                    && Count($"SELECT COUNT(*) FROM messages m {Where(["m.id = $id", .. visibility])}", [.. parameters, ("$id", original)]) > 0)
                {
                    originals.Add(ReadMessage(original));
                }
            }

            string subject = ReadMessage(Ids($"SELECT m.id FROM messages m {where} ORDER BY m.id LIMIT 1", parameters)[0]).Message.Subject;
            Dictionary<string, AgentAppearance> appearances = messages
                .Concat(originals)
                .Concat(previous is null ? [] : [previous])
                .Select(message => message.Message.From.ToString())
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(address => address, Appearance, StringComparer.Ordinal);
            return new StoredThread(threadId, subject, Starter(threadId), appearances, messages, skip, total, previous, originals, all - total);
        }
    }

    /// <summary>
    /// Records the starter of the conversation that <paramref name="message"/> starts, and the appearance of its sender
    /// with a random avatar color if the sender has none.
    /// </summary>
    /// <remarks>The caller holds the lock and a transaction.</remarks>
    private void RecordThreadAndAvatar(MailMessage message)
    {
        if (message.Id == message.Thread)
        {
            Run("INSERT OR IGNORE INTO threads (id, starter) VALUES ($id, $starter)", ("$id", message.Id), ("$starter", message.From.ToString()));
        }

        RecordAppearance(message.From.ToString());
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

    private StoredMessage ReadMessage(string messageId)
    {
        using SqliteCommand command = Command("SELECT json, submitted_at FROM messages WHERE id = $id", ("$id", messageId));
        using SqliteDataReader reader = command.ExecuteReader();
        reader.Read();
        return new StoredMessage(DeserializeMessage(reader.GetString(0)), ParseTime(reader.GetString(1)), ReadRecipients(messageId));
    }

    private List<string> Ids(string sql, List<(string, string?)> parameters)
    {
        using SqliteCommand command = Command(sql, [.. parameters]);
        using SqliteDataReader reader = command.ExecuteReader();
        var ids = new List<string>();
        while (reader.Read())
        {
            ids.Add(reader.GetString(0));
        }

        return ids;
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
/// <param name="LastAppearance">The appearance of the sender of <paramref name="Last"/>.</param>
internal sealed record StoredThreadSummary(string Thread, string Subject, string? Starter, int Messages, StoredMessage Last, AgentAppearance LastAppearance);

/// <summary>
/// One page of the visible messages of a conversation.
/// </summary>
/// <param name="Thread">The thread identifier.</param>
/// <param name="Subject">The subject of the oldest visible message.</param>
/// <param name="Starter">The address of the starter, or <see langword="null"/> if it was not recorded.</param>
/// <param name="Appearances">The appearance of each sender of <paramref name="Messages"/>, <paramref name="Previous"/> and <paramref name="Originals"/>.</param>
/// <param name="Messages">The messages of the page, oldest first.</param>
/// <param name="Offset">The position of the first message of the page among the visible messages.</param>
/// <param name="Total">The number of visible messages.</param>
/// <param name="Previous">The visible message before the page, or <see langword="null"/> on the first page.</param>
/// <param name="Originals">The visible messages that a message of the page replies to and that are not on the page.</param>
/// <param name="Hidden">The number of messages of the conversation that are not visible.</param>
internal sealed record StoredThread(
    string Thread,
    string Subject,
    string? Starter,
    IReadOnlyDictionary<string, AgentAppearance> Appearances,
    IReadOnlyList<StoredMessage> Messages,
    int Offset,
    int Total,
    StoredMessage? Previous,
    IReadOnlyList<StoredMessage> Originals,
    int Hidden);
