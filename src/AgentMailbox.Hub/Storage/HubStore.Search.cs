using System.Text;

using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Storage;

/// <summary>
/// The full-text index of messages, see <c>docs/Review.md</c> section 8.3.
/// </summary>
/// <remarks>
/// The FTS5 table <c>message_text</c> holds, for each message, the subject, the body and the addresses, tokenized into trigrams.
/// A query of at least <see cref="MinIndexedLength"/> characters is a quoted phrase of the index, which matches substrings and ignores
/// case. A shorter query has no trigram, therefore it scans the indexed text with the function <c>contains_text</c>, which applies
/// the same comparison as before the index existed. Neither path reads the stored message JSON.
/// </remarks>
internal sealed partial class HubStore
{
    /// <summary>
    /// The shortest query, in characters, that the trigram index can answer.
    /// </summary>
    internal const int MinIndexedLength = 3;

    /// <summary>
    /// Creates the index and the function of short queries, and indexes the messages of a database that has no index.
    /// </summary>
    private void OpenSearchIndex()
    {
        _connection.CreateFunction("contains_text", (string text, string query) => text.Contains(query, StringComparison.OrdinalIgnoreCase), isDeterministic: true);

        using SqliteCommand exists = Command("SELECT COUNT(*) FROM sqlite_master WHERE name = 'message_text'");
        if (Convert.ToInt64(exists.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) > 0)
        {
            return;
        }

        using SqliteTransaction transaction = _connection.BeginTransaction();
        Execute("CREATE VIRTUAL TABLE message_text USING fts5(message_id UNINDEXED, text, tokenize = 'trigram')");
        var messages = new List<(string Id, string Json)>();
        using (SqliteCommand all = Command("SELECT id, json FROM messages"))
        using (SqliteDataReader reader = all.ExecuteReader())
        {
            while (reader.Read())
            {
                messages.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        foreach ((string id, string json) in messages)
        {
            IndexMessage(id, DeserializeMessage(json));
        }

        transaction.Commit();
    }

    /// <summary>
    /// Adds a message to the index. The caller holds the lock.
    /// </summary>
    private void IndexMessage(string id, MailMessage message) =>
        Run("INSERT INTO message_text (message_id, text) VALUES ($id, $text)", ("$id", id), ("$text", SearchText(message)));

    /// <summary>
    /// Returns the indexed text of a message: the subject, the body, the sender and the recipients, one per line.
    /// </summary>
    internal static string SearchText(MailMessage message) =>
        string.Join('\n', [message.Subject, message.Body, message.From.ToString(), .. message.To.Concat(message.Cc).Select(address => address.ToString())]);

    /// <summary>
    /// Returns the SQL condition that a message <c>m</c> contains <paramref name="text"/>, and its parameter.
    /// </summary>
    internal static (string Condition, (string Name, string? Value) Parameter) TextCondition(string text) =>
        text.EnumerateRunes().Count() >= MinIndexedLength
            ? ("m.id IN (SELECT message_id FROM message_text WHERE message_text MATCH $text)", ("$text", Phrase(text)))
            : ("m.id IN (SELECT message_id FROM message_text WHERE contains_text(text, $text))", ("$text", text));

    /// <summary>
    /// Returns <paramref name="text"/> as an FTS5 phrase, in which every character is literal.
    /// </summary>
    internal static string Phrase(string text) => new StringBuilder(text.Length + 2).Append('"').Append(text.Replace("\"", "\"\"", StringComparison.Ordinal)).Append('"').ToString();
}
