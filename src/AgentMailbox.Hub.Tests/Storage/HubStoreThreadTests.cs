using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.ConsoleApi;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

using Microsoft.Data.Sqlite;

namespace AgentMailbox.Hub.Tests.Storage;

/// <summary>
/// Tests the conversations of the console, see <c>docs/Review.md</c> section 8.5.
/// </summary>
public sealed class HubStoreThreadTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("amb-threads-").FullName;
    private readonly HubStore _store;

    public HubStoreThreadTests()
    {
        _store = new HubStore(DatabasePath);
        foreach (string machine in new[] { "ws1", "gpu2", "lab3" })
        {
            Assert.True(_store.AddMachine(machine, "hash-" + machine));
        }

        // alice owns ws1 and sees what involves ws1; bob owns lab3 only.
        Assert.True(_store.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_store.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Assert.True(_store.AddOwner("ws1", "alice"));
        Assert.True(_store.AddOwner("lab3", "bob"));
    }

    private string DatabasePath => Path.Combine(_dir, "hub.db");

    public void Dispose()
    {
        _store.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_dir, recursive: true);
    }

    private MailMessage Send(string from, string to, string subject, MailMessage? replyTo = null, string body = "body")
    {
        string id = MessageId.New();
        var message = new MailMessage
        {
            Id = id,
            Thread = replyTo?.Thread ?? id,
            InReplyTo = replyTo?.Id,
            From = AgentAddress.Parse(from),
            To = [AgentAddress.Parse(to)],
            Subject = subject,
            Body = body,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Assert.Equal(InsertOutcome.Inserted, _store.InsertMessage(message, outboundReview: false));
        return message;
    }

    private void Sql(string sql)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Fact]
    public void FindThread_ReturnsMessagesOldestFirstWithStarterAndAppearances()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "Benchmark");
        MailMessage reply = Send("codex@gpu2", "claude@ws1", "Re: Benchmark", root);
        Send("claude@ws1", "codex@gpu2", "Re: Re: Benchmark", reply);

        StoredThread thread = _store.FindThread(root.Id, visibleTo: null, offset: null, limit: 500)!;

        Assert.Equal(["Benchmark", "Re: Benchmark", "Re: Re: Benchmark"], thread.Messages.Select(m => m.Message.Subject));
        Assert.Equal(("Benchmark", "claude@ws1", 0, 3, 0), (thread.Subject, thread.Starter, thread.Offset, thread.Total, thread.Hidden));
        Assert.Null(thread.Previous);
        Assert.Equal(["claude@ws1", "codex@gpu2"], thread.Appearances.Keys.Order(StringComparer.Ordinal));
        Assert.All(thread.Appearances.Values, a => Assert.InRange(a.Color, 0, AgentAppearanceRules.Colors - 1));
    }

    [Fact]
    public void AppearanceColor_IsChosenOnceForEachSender()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "s");
        int first = _store.FindThread(root.Id, null, null, 500)!.Appearances["claude@ws1"].Color;
        for (int i = 0; i < 20; i++)
        {
            Send("claude@ws1", "codex@gpu2", "s", root);
        }

        Assert.Equal(first, _store.FindThread(root.Id, null, null, 500)!.Appearances["claude@ws1"].Color);
    }

    [Fact]
    public void AppearanceColor_IsRandomAcrossSenders()
    {
        // With 8 colors, 40 senders that all receive the same color would happen with probability 8^-39.
        var colors = new HashSet<int>();
        MailMessage root = Send("agent0@ws1", "codex@gpu2", "s");
        for (int i = 1; i < 40; i++)
        {
            Send($"agent{i}@ws1", "codex@gpu2", "s", root);
        }

        colors.UnionWith(_store.FindThread(root.Id, null, null, 500)!.Appearances.Values.Select(a => a.Color));
        Assert.True(colors.Count > 1);
    }

    [Fact]
    public void FindThread_CountsHiddenMessagesAndTakesSubjectOfOldestVisible()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "Root");
        MailMessage aside = Send("codex@gpu2", "dsh@lab3", "Aside", root);
        Send("dsh@lab3", "codex@gpu2", "Back", aside);

        StoredThread forAlice = _store.FindThread(root.Id, "alice", null, 500)!;
        StoredThread forBob = _store.FindThread(root.Id, "bob", null, 500)!;

        Assert.Equal(["Root"], forAlice.Messages.Select(m => m.Message.Subject));
        Assert.Equal(2, forAlice.Hidden);
        Assert.Equal(["Aside", "Back"], forBob.Messages.Select(m => m.Message.Subject));
        Assert.Equal(1, forBob.Hidden);
        Assert.Equal(("Aside", "claude@ws1"), (forBob.Subject, forBob.Starter));
        Assert.Equal(["codex@gpu2", "dsh@lab3"], forBob.Appearances.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FindThread_NoVisibleMessage_ReturnsNull()
    {
        MailMessage root = Send("codex@gpu2", "dsh@gpu2", "Private");

        Assert.Null(_store.FindThread(root.Id, "alice", null, 500));
        Assert.Null(_store.FindThread(MessageId.New(), null, null, 500));
    }

    private (MailMessage Root, List<MailMessage> All) Chain(int count)
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "m0");
        var all = new List<MailMessage> { root };
        for (int i = 1; i < count; i++)
        {
            all.Add(Send(i % 2 == 0 ? "claude@ws1" : "codex@gpu2", i % 2 == 0 ? "codex@gpu2" : "claude@ws1", "m" + i, all[^1]));
        }

        return (root, all);
    }

    [Fact]
    public void FindThread_WithoutOffset_ReturnsTheLastPageWithThePreviousMessage()
    {
        (MailMessage root, _) = Chain(5);

        StoredThread thread = _store.FindThread(root.Id, null, offset: null, limit: 2)!;

        Assert.Equal(["m4"], thread.Messages.Select(m => m.Message.Subject));
        Assert.Equal(("m0", 4, 5, "m3"), (thread.Subject, thread.Offset, thread.Total, thread.Previous?.Message.Subject));
    }

    [Fact]
    public void FindThread_Offset_ReturnsThatPage()
    {
        (MailMessage root, _) = Chain(5);

        StoredThread first = _store.FindThread(root.Id, null, offset: 0, limit: 2)!;
        StoredThread middle = _store.FindThread(root.Id, null, offset: 2, limit: 2)!;
        StoredThread beyond = _store.FindThread(root.Id, null, offset: 10, limit: 2)!;

        Assert.Equal(["m0", "m1"], first.Messages.Select(m => m.Message.Subject));
        Assert.Null(first.Previous);
        Assert.Equal(["m2", "m3"], middle.Messages.Select(m => m.Message.Subject));
        Assert.Equal("m1", middle.Previous?.Message.Subject);
        Assert.Equal((0, 5), (beyond.Messages.Count, beyond.Total));
    }

    [Fact]
    public void FindThread_At_ReturnsThePageContainingTheMessage()
    {
        (MailMessage root, List<MailMessage> all) = Chain(5);

        StoredThread thread = _store.FindThread(root.Id, null, offset: 0, limit: 2, at: all[3].Id)!;

        Assert.Equal(2, thread.Offset);
        Assert.Equal(["m2", "m3"], thread.Messages.Select(m => m.Message.Subject));
    }

    [Fact]
    public void FindThread_AtHiddenOrForeignMessage_ReturnsNull()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "Root");
        MailMessage aside = Send("codex@gpu2", "dsh@lab3", "Aside", root);
        MailMessage other = Send("claude@ws1", "codex@gpu2", "Other");

        Assert.Null(_store.FindThread(root.Id, "alice", null, 10, at: aside.Id));
        Assert.Null(_store.FindThread(root.Id, null, null, 10, at: other.Id));
    }

    [Fact]
    public void FindThread_ReturnsVisibleOriginalsOutsideThePage()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "Task");
        MailMessage aside = Send("codex@gpu2", "dsh@lab3", "Aside", root);
        Send("codex@gpu2", "claude@ws1", "Second", root);
        Send("codex@gpu2", "claude@ws1", "Reply to aside", aside);
        Send("dsh@lab3", "claude@ws1", "Back", aside);

        // alice sees Task, Second, "Reply to aside" and Back; the last page of size 2 holds the last two, which reply to the hidden Aside.
        StoredThread thread = _store.FindThread(root.Id, "alice", offset: null, limit: 2)!;

        Assert.Equal(["Reply to aside", "Back"], thread.Messages.Select(m => m.Message.Subject));
        Assert.Empty(thread.Originals);
        StoredThread middle = _store.FindThread(root.Id, "alice", offset: 1, limit: 1)!;
        Assert.Equal(["Task"], middle.Originals.Select(m => m.Message.Subject));
        Assert.Contains("claude@ws1", middle.Appearances.Keys);
    }

    [Fact]
    public void SetAppearance_ReplacesTheAppearanceAndKeepsItAcrossMessages()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "s");

        _store.SetAppearance("claude@ws1", new AgentAppearance("Claude", 3, "claude"));
        Send("claude@ws1", "codex@gpu2", "s", root);

        Assert.Equal(new AgentAppearance("Claude", 3, "claude"), _store.FindThread(root.Id, null, null, 10)!.Appearances["claude@ws1"]);
        Assert.Equal(new AgentAppearance(null, 0, null), _store.FindAppearance("nobody@ws1"));
        Assert.Equal(["claude@ws1"], _store.AppearanceAddresses());
    }

    [Fact]
    public void QueryThreads_GroupsVisibleMessagesNewestConversationFirst()
    {
        MailMessage first = Send("claude@ws1", "codex@gpu2", "First");
        MailMessage second = Send("claude@ws1", "codex@gpu2", "Second");
        Send("codex@gpu2", "claude@ws1", "Re: First", first, body: "line one\nline two");
        Send("codex@gpu2", "dsh@lab3", "Not for alice", second);

        (IReadOnlyList<StoredThreadSummary> items, int total) = _store.QueryThreads("alice", null, null, 0, 50);

        Assert.Equal(2, total);
        Assert.Equal([first.Thread, second.Thread], items.Select(t => t.Thread));
        Assert.Equal(("First", "claude@ws1", 2, "Re: First"), (items[0].Subject, items[0].Starter, items[0].Messages, items[0].Last.Message.Subject));
        Assert.Equal((1, "Second"), (items[1].Messages, items[1].Last.Message.Subject));
        Assert.Equal([2, 2], _store.QueryThreads(null, null, null, 0, 50).Items.Select(t => t.Messages));
    }

    [Fact]
    public void QueryThreads_FilterMatchesAnyMessageAndCountsAllVisible()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "Benchmark");
        Send("codex@gpu2", "claude@ws1", "Re: Benchmark", root, body: "throughput rose by 12%");
        Send("claude@ws1", "codex@gpu2", "Unrelated");

        (IReadOnlyList<StoredThreadSummary> items, int total) = _store.QueryThreads(null, null, "throughput", 0, 50);
        StoredThreadSummary thread = Assert.Single(items);

        Assert.Equal((1, root.Thread, 2), (total, thread.Thread, thread.Messages));
        (IReadOnlyList<StoredThreadSummary> page, int gpu2) = _store.QueryThreads(null, "gpu2", null, 1, 1);
        Assert.Equal((2, root.Thread), (gpu2, Assert.Single(page).Thread));
        Assert.Equal(0, _store.QueryThreads(null, "lab3", null, 0, 50).Total);
    }

    [Fact]
    public void Starter_SurvivesRemovalOfTheFirstMessageAndIsRemovedWithTheConversation()
    {
        MailMessage root = Send("claude@ws1", "codex@gpu2", "Root");
        MailMessage reply = Send("codex@gpu2", "claude@ws1", "Re: Root", root);
        Sql($"""
            UPDATE recipients SET status = 'read', notified_status = 'read';
            UPDATE messages SET submitted_at = '2020-01-01T00:00:00.0000000+00:00' WHERE id = '{root.Id}';
            """);

        _store.RemoveBefore(new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero), messages: true, audit: false);

        StoredThread thread = _store.FindThread(root.Id, null, null, 500)!;
        Assert.Equal([reply.Id], thread.Messages.Select(m => m.Message.Id));
        Assert.Equal(("claude@ws1", "Re: Root"), (thread.Starter, thread.Subject));

        _store.RemoveBefore(DateTimeOffset.UtcNow.AddMinutes(1), messages: true, audit: false);

        Assert.Null(_store.FindThread(root.Id, null, null, 500));
        Send("dsh@lab3", "codex@gpu2", "Other");
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM threads WHERE id = '{root.Id}'";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    [Theory]
    [InlineData("short", "short")]
    [InlineData("two\nlines\r\nhere", "two lines here")]
    public void Preview_JoinsLines(string body, string expected)
    {
        Assert.Equal(expected, ConsoleEndpoints.Preview(body));
    }

    [Fact]
    public void Preview_TruncatesWithoutSplittingSurrogatePairs()
    {
        string body = new string('a', ConsoleEndpoints.PreviewLength - 1) + "😀tail";

        string preview = ConsoleEndpoints.Preview(body);

        Assert.Equal(ConsoleEndpoints.PreviewLength - 1, preview.Length);
        Assert.Equal(new string('a', ConsoleEndpoints.PreviewLength - 1), preview);
    }
}
