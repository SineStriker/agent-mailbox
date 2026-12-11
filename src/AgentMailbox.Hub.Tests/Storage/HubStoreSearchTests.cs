using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

/// <summary>
/// Tests the full-text search of messages, see <c>docs/Review.md</c> section 8.3.
/// </summary>
public sealed class HubStoreSearchTests : IDisposable
{
    private static readonly HashSet<string> None = [];

    private readonly string _dir = Directory.CreateTempSubdirectory("amb-search-").FullName;

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private static MailMessage Message(string subject, string body, string to = "codex@gpu2", string? cc = null)
    {
        string id = MessageId.New();
        return new MailMessage
        {
            Id = id,
            Thread = id,
            From = AgentAddress.Parse("claude@ws1"),
            To = [AgentAddress.Parse(to)],
            Cc = cc is null ? [] : [AgentAddress.Parse(cc)],
            Subject = subject,
            Body = body,
            CreatedAt = DateTimeOffset.UtcNow,
        };
    }

    private HubStore Open()
    {
        var store = new HubStore(DatabasePath);
        store.AddMachine("ws1", "hash-ws1");
        store.AddMachine("gpu2", "hash-gpu2");
        store.AddMachine("lab3", "hash-lab3");
        return store;
    }

    private static string[] Search(HubStore store, string text, string? machine = null) =>
        [.. store.QueryMessages(null, machine, text, 0, 100).Items.Select(m => m.Message.Subject)];

    [Fact]
    public void Search_MatchesSubstringsOfEveryFieldIgnoringCase()
    {
        using HubStore store = Open();
        store.InsertMessage(Message("基准测试结果", "吞吐量提升了 12%"), false, None);
        store.InsertMessage(Message("Add retries", "Wrap the HUB connection", cc: "dsh@lab3"), false, None);

        Assert.Equal(["基准测试结果"], Search(store, "测试结"));
        Assert.Equal(["基准测试结果"], Search(store, "提升了 12%"));
        Assert.Equal(["Add retries"], Search(store, "hub conn"));
        Assert.Equal(["Add retries"], Search(store, "DSH@LAB3"));
        Assert.Equal(2, Search(store, "claude@ws1").Length);
        Assert.Empty(Search(store, "retries hub"));
    }

    [Theory]
    [InlineData("12")]
    [InlineData("测试")]
    [InlineData("%")]
    public void Search_ShorterThanTrigram_ScansIndexedText(string text)
    {
        using HubStore store = Open();
        store.InsertMessage(Message("基准测试结果", "吞吐量提升了 12%"), false, None);
        store.InsertMessage(Message("Other", "nothing"), false, None);

        Assert.Equal(["基准测试结果"], Search(store, text));
    }

    [Fact]
    public void Search_ShortQuery_IgnoresCase()
    {
        using HubStore store = Open();
        store.InsertMessage(Message("Go", "body"), false, None);

        Assert.Equal(["Go"], Search(store, "gO"));
    }

    [Theory]
    [InlineData("say \"hi\" now")]
    [InlineData("a AND b")]
    [InlineData("x* NEAR(y)")]
    [InlineData("col:on -- not")]
    public void Search_QuerySyntaxCharacters_AreLiteral(string text)
    {
        using HubStore store = Open();
        store.InsertMessage(Message("Special", "prefix " + text + " suffix"), false, None);
        store.InsertMessage(Message("Plain", "a b x y say hi now col on not"), false, None);

        Assert.Equal(["Special"], Search(store, text));
    }

    [Fact]
    public void Search_CombinesWithMachineFilterAndPaging()
    {
        using HubStore store = Open();
        store.InsertMessage(Message("deploy one", "x", to: "codex@gpu2"), false, None);
        store.InsertMessage(Message("deploy two", "x", to: "dsh@lab3"), false, None);
        store.InsertMessage(Message("deploy three", "x", to: "dsh@lab3"), false, None);

        Assert.Equal(["deploy three", "deploy two"], Search(store, "deploy", "lab3"));
        (IReadOnlyList<StoredMessage> items, int total) = store.QueryMessages(null, null, "deploy", 1, 1);
        Assert.Equal((3, "deploy two"), (total, items.Single().Message.Subject));
    }

    [Fact]
    public void Open_DatabaseWithoutIndex_IndexesExistingMessages()
    {
        using (HubStore store = Open())
        {
            store.InsertMessage(Message("旧的消息", "written before the index"), false, None);
        }

        using (var connection = new SqliteConnection($"Data Source={DatabasePath}"))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "DROP TABLE message_text";
            command.ExecuteNonQuery();
        }

        using HubStore reopened = Open();
        Assert.Equal(["旧的消息"], Search(reopened, "before the"));
        Assert.Equal(["旧的消息"], Search(reopened, "旧的"));
    }
}
