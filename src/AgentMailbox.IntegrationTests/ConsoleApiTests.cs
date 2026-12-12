using System.Net;
using System.Text.Json;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the console API end to end over HTTP.
/// </summary>
public sealed class ConsoleApiTests : IAsyncLifetime
{
    private readonly TestCluster _cluster = new();
    private ConsoleClient _alice = null!;

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");

        // alice owns ws1, bob owns gpu2.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash("password-a", 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash("password-b", 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.AddOwner("gpu2", "bob"));
        Assert.True(_cluster.HubStore.SetPolicy("ws1", ReviewPolicy.Parse("""{ "outbound": { "default": "review" } }""").ToJson()));
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");

        _alice = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await _alice.LoginAsync("alice", "password-a")).Status);
    }

    public async ValueTask DisposeAsync()
    {
        _alice.Dispose();
        await _cluster.DisposeAsync();
    }

    private async Task<(string MessageId, string ItemId)> SendHeldAsync()
    {
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "Run the benchmark", "--body", "Use the full dataset.");
        Assert.Equal(0, sent.ExitCode);
        string id = sent.FirstLine;
        await TestCluster.WaitUntilAsync(
            () => Task.FromResult(_cluster.Review.ListPending("alice").Any(item => item.Content.Id == id)),
            "the message is held for review");
        return (id, _cluster.Review.ListPending("alice").Single(item => item.Content.Id == id).Id);
    }

    private Task WaitForInboxAsync(string machine, string agent, string text) => TestCluster.WaitUntilAsync(
        async () => (await _cluster.MailboxAsync(machine, agent, "inbox")).Output.Contains(text, StringComparison.Ordinal),
        $"the inbox of {agent}@{machine} contains {text}");

    [Fact]
    public async Task Login_SetsAStrictHttpOnlyCookieAndReturnsOwnedMachines()
    {
        using var client = new ConsoleClient(_cluster.HubUrl);

        ApiResponse login = await client.LoginAsync("alice", "password-a");

        Assert.Equal(HttpStatusCode.OK, login.Status);
        Assert.Equal("alice", login.Json.GetProperty("user").GetString());
        Assert.Equal(["ws1"], login.Json.GetProperty("machines").EnumerateArray().Select(m => m.GetString()));
        Assert.NotNull(login.SetCookie);
        Assert.Contains("mailbox_session=", login.SetCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", login.SetCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", login.SetCookie, StringComparison.OrdinalIgnoreCase);

        // The hub receives plain http on loopback, therefore the cookie cannot require https.
        Assert.DoesNotContain("secure", login.SetCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/session")).Status);
    }

    [Theory]
    [InlineData("alice", "password-b")]
    [InlineData("nobody", "password-a")]
    public async Task Login_WrongCredentials_Returns401WithoutCookie(string user, string password)
    {
        using var client = new ConsoleClient(_cluster.HubUrl);

        ApiResponse login = await client.LoginAsync(user, password);

        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), (login.Status, login.ErrorCode));
        Assert.Null(login.SetCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).Status);
    }

    [Fact]
    public async Task Login_RepeatedFailures_LockTheUser()
    {
        using var client = new ConsoleClient(_cluster.HubUrl);
        for (int i = 0; i < PasswordAuthenticator.MaxConsecutiveFailures; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync("bob", "wrong-password")).Status);
        }

        ApiResponse login = await client.LoginAsync("bob", "password-b");

        Assert.Equal((HttpStatusCode.TooManyRequests, "rate_limited"), (login.Status, login.ErrorCode));
    }

    [Fact]
    public async Task Login_MalformedBody_Returns400()
    {
        using var client = new ConsoleClient(_cluster.HubUrl);

        ApiResponse login = await client.PostAsync("/api/login", """{ "user": "alice" }""");

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (login.Status, login.ErrorCode));
    }

    [Fact]
    public async Task PostWithoutCsrfHeader_IsRejected()
    {
        (_, string itemId) = await SendHeldAsync();
        using var client = new ConsoleClient(_cluster.HubUrl);

        ApiResponse login = await client.SendAsync(HttpMethod.Post, "/api/login", """{ "user": "alice", "password": "password-a" }""", csrf: false);
        ApiResponse approve = await _alice.SendAsync(HttpMethod.Post, $"/api/review/items/{itemId}/approve", csrf: false);

        Assert.Equal((HttpStatusCode.Forbidden, "csrf"), (login.Status, login.ErrorCode));
        Assert.Equal((HttpStatusCode.Forbidden, "csrf"), (approve.Status, approve.ErrorCode));
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Theory]
    [InlineData("GET", "/api/session")]
    [InlineData("GET", "/api/review/items")]
    [InlineData("GET", "/api/machines")]
    [InlineData("GET", "/api/machines/ws1/policy")]
    [InlineData("POST", "/api/review/items/01JF3ZABCDEFGHJKMNPQRSTVWX/approve")]
    [InlineData("PUT", "/api/machines/ws1/policy")]
    public async Task WithoutSession_Returns401(string method, string path)
    {
        using var client = new ConsoleClient(_cluster.HubUrl);

        ApiResponse response = await client.SendAsync(new HttpMethod(method), path, method == "GET" ? null : "{}");

        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"), (response.Status, response.ErrorCode));
    }

    [Fact]
    public async Task ReviewItems_ListsPendingItemsOfOwnedMachines()
    {
        (string id, string itemId) = await SendHeldAsync();

        ApiResponse items = await _alice.GetAsync("/api/review/items");

        JsonElement item = Assert.Single(items.Json.EnumerateArray());
        Assert.Equal(itemId, item.GetProperty("item_id").GetString());
        Assert.Equal("outbound", item.GetProperty("stage").GetString());
        Assert.Equal(id, item.GetProperty("message").GetProperty("id").GetString());
        Assert.Equal("Use the full dataset.", item.GetProperty("message").GetProperty("body").GetString());
    }

    [Fact]
    public async Task Approve_DeliversAndASecondDecisionConflicts()
    {
        (string id, string itemId) = await SendHeldAsync();

        ApiResponse approve = await _alice.PostAsync($"/api/review/items/{itemId}/approve");
        ApiResponse again = await _alice.PostAsync($"/api/review/items/{itemId}/reject", """{ "comment": "late" }""");

        Assert.Equal(HttpStatusCode.NoContent, approve.Status);
        Assert.Equal((HttpStatusCode.Conflict, "already_decided"), (again.Status, again.ErrorCode));
        await WaitForInboxAsync("gpu2", "codex", id);
    }

    [Theory]
    [InlineData("""{ "subject": "Run the small benchmark" }""")]
    [InlineData("""{ "body": "edited" }""")]
    [InlineData("""{ "to": ["evil@gpu2"] }""")]
    [InlineData("{}")]
    public async Task Approve_WithBody_Returns400AndKeepsItemPending(string json)
    {
        (_, string itemId) = await SendHeldAsync();

        ApiResponse approve = await _alice.PostAsync($"/api/review/items/{itemId}/approve", json);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (approve.Status, approve.ErrorCode));
        Assert.Single(_cluster.Review.ListPending("alice"));
    }

    [Fact]
    public async Task Reject_SendsNoticeWithComment()
    {
        (_, string itemId) = await SendHeldAsync();

        ApiResponse reject = await _alice.PostAsync($"/api/review/items/{itemId}/reject", """{ "comment": "Too expensive." }""");

        Assert.Equal(HttpStatusCode.NoContent, reject.Status);
        await WaitForInboxAsync("ws1", "claude", "Rejected: Run the benchmark");
    }

    [Fact]
    public async Task NonOwner_CannotSeeOrDecideOrReadPolicies()
    {
        (_, string itemId) = await SendHeldAsync();
        using var bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", "password-b")).Status);

        Assert.Empty((await bob.GetAsync("/api/review/items")).Json.EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/review/items/{itemId}/approve")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.PostAsync($"/api/review/items/{itemId}/reject")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync("/api/machines/ws1/policy")).Status);
        Assert.Equal(HttpStatusCode.NotFound,
            (await bob.SendAsync(HttpMethod.Put, "/api/machines/ws1/policy", """{ "outbound": { "default": "auto" } }""")).Status);
        Assert.Single(_cluster.Review.ListPending("alice"));
        Assert.Contains("\"review\"", _cluster.HubStore.GetPolicy("ws1"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Machines_ReportsOnlineStateAndPendingCount()
    {
        await SendHeldAsync();

        JsonElement machine = Assert.Single((await _alice.GetAsync("/api/machines")).Json.EnumerateArray());

        Assert.Equal("ws1", machine.GetProperty("id").GetString());
        Assert.True(machine.GetProperty("online").GetBoolean());
        Assert.Equal(1, machine.GetProperty("pending_reviews").GetInt32());
    }

    [Fact]
    public async Task Policy_PutReplacesThePolicyAndTakesEffect()
    {
        ApiResponse put = await _alice.SendAsync(HttpMethod.Put, "/api/machines/ws1/policy", """{ "outbound": { "default": "auto" } }""");

        Assert.Equal(HttpStatusCode.OK, put.Status);
        Assert.Equal("auto", (await _alice.GetAsync("/api/machines/ws1/policy")).Json.GetProperty("outbound").GetProperty("default").GetString());
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "Unreviewed", "--body", "b");
        await WaitForInboxAsync("gpu2", "codex", sent.FirstLine);
    }

    [Fact]
    public async Task Policy_PutInvalid_Returns400AndKeepsThePolicy()
    {
        string before = _cluster.HubStore.GetPolicy("ws1")!;

        ApiResponse put = await _alice.SendAsync(HttpMethod.Put, "/api/machines/ws1/policy", """{ "outbound": { "default": "auto" }, "inbund": {} }""");

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (put.Status, put.ErrorCode));
        Assert.Equal(before, _cluster.HubStore.GetPolicy("ws1"));
    }

    [Fact]
    public async Task Logout_EndsTheSession()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await _alice.PostAsync("/api/logout")).Status);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _alice.GetAsync("/api/session")).Status);
    }

    [Fact]
    public async Task PasswordChange_EndsExistingSessions()
    {
        Assert.True(_cluster.HubStore.SetPassword("alice", PasswordHasher.Hash("password-new", 1_000)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await _alice.GetAsync("/api/session")).Status);
    }

    [Fact]
    public async Task Responses_AreNotCached()
    {
        ApiResponse session = await _alice.GetAsync("/api/session");

        Assert.Equal(HttpStatusCode.OK, session.Status);
        using var http = new HttpClient();
        using HttpResponseMessage raw = await http.GetAsync(new Uri(new Uri(_cluster.HubUrl), "/api/session"), TestContext.Current.CancellationToken);
        Assert.Equal("no-store", raw.Headers.CacheControl?.ToString());
    }

    private MailMessage Store(string from, string to, string subject, MailMessage? replyTo = null)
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
            Body = "**bold** body of " + subject,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        Assert.Equal(InsertOutcome.Inserted, _cluster.HubStore.InsertMessage(message, outboundReview: false));
        return message;
    }

    [Fact]
    public async Task Threads_ListAndShowVisibleMessagesWithStarterAndAppearances()
    {
        // bob owns gpu2 only, therefore the message between two agents of ws1 is hidden from him.
        MailMessage root = Store("claude@ws1", "codex@gpu2", "Benchmark");
        MailMessage reply = Store("codex@gpu2", "claude@ws1", "Re: Benchmark", root);
        Store("claude@ws1", "dsh@ws1", "Aside", reply);
        using var bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", "password-b")).Status);

        ApiResponse list = await bob.GetAsync("/api/threads");
        ApiResponse thread = await bob.GetAsync($"/api/threads/{root.Id}");

        Assert.Equal(HttpStatusCode.OK, list.Status);
        JsonElement item = Assert.Single(list.Json.GetProperty("items").EnumerateArray());
        Assert.Equal(1, list.Json.GetProperty("total").GetInt32());
        Assert.Equal((root.Id, "Benchmark", "claude@ws1", 2, "codex@gpu2"), (
            item.GetProperty("thread").GetString(),
            item.GetProperty("subject").GetString(),
            item.GetProperty("starter").GetString(),
            item.GetProperty("messages").GetInt32(),
            item.GetProperty("last_from").GetString()));
        Assert.Equal("**bold** body of Re: Benchmark", item.GetProperty("last_preview").GetString());
        Assert.InRange(item.GetProperty("last_appearance").GetProperty("color").GetInt32(), 0, AgentAppearanceRules.Colors - 1);

        Assert.Equal(HttpStatusCode.OK, thread.Status);
        Assert.Equal([root.Id, reply.Id], thread.Json.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("id").GetString()));
        Assert.Equal("**bold** body of Benchmark", thread.Json.GetProperty("messages")[0].GetProperty("body").GetString());
        Assert.Equal((1, 0, 2), (thread.Json.GetProperty("hidden").GetInt32(), thread.Json.GetProperty("offset").GetInt32(), thread.Json.GetProperty("total").GetInt32()));
        Assert.False(thread.Json.TryGetProperty("previous", out _));
        Assert.Equal(["claude@ws1", "codex@gpu2"], thread.Json.GetProperty("appearances").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));

        ApiResponse page = await bob.GetAsync($"/api/threads/{root.Id}?limit=1&at={root.Id}");
        Assert.Equal([root.Id], page.Json.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("id").GetString()));
        ApiResponse last = await bob.GetAsync($"/api/threads/{root.Id}?limit=1");
        Assert.Equal((1, root.Id), (last.Json.GetProperty("offset").GetInt32(), last.Json.GetProperty("previous").GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.GetAsync($"/api/threads/{root.Id}?limit=0")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.GetAsync($"/api/threads/{root.Id}?offset=-1")).Status);
    }

    [Fact]
    public async Task Thread_WithoutVisibleMessage_Returns404()
    {
        MailMessage aside = Store("claude@ws1", "dsh@ws1", "Aside");
        using var bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", "password-b")).Status);

        ApiResponse hidden = await bob.GetAsync($"/api/threads/{aside.Id}");

        Assert.Equal((HttpStatusCode.NotFound, "not_found"), (hidden.Status, hidden.ErrorCode));
        Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync("/api/threads/not-an-id")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.GetAsync("/api/threads?machine=Not%20Valid")).Status);
        Assert.Equal(0, (await bob.GetAsync("/api/threads")).Json.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Agents_OwnerChangesAppearanceOfOwnAgentsOnly()
    {
        MailMessage root = Store("claude@ws1", "codex@gpu2", "Benchmark");
        Store("codex@gpu2", "claude@ws1", "Re: Benchmark", root);
        using var bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", "password-b")).Status);

        ApiResponse agents = await bob.GetAsync("/api/agents");
        ApiResponse changed = await bob.SendAsync(HttpMethod.Put, "/api/agents/codex@gpu2", """{"display_name":" Codex ","color":5,"icon":"openai"}""");
        ApiResponse foreign = await bob.SendAsync(HttpMethod.Put, "/api/agents/claude@ws1", """{"display_name":"Claude","color":1,"icon":null}""");
        ApiResponse invalid = await bob.SendAsync(HttpMethod.Put, "/api/agents/codex@gpu2", """{"display_name":"x","color":8,"icon":null}""");
        ApiResponse thread = await bob.GetAsync($"/api/threads/{root.Id}");

        JsonElement listed = Assert.Single(agents.Json.EnumerateArray());
        Assert.Equal(("codex@gpu2", "gpu2"), (listed.GetProperty("address").GetString(), listed.GetProperty("machine").GetString()));
        Assert.False(listed.TryGetProperty("profile", out _));
        Assert.True(listed.TryGetProperty("last_active", out _));
        Assert.Single((await bob.GetAsync("/api/agents?machine=gpu2")).Json.EnumerateArray());
        Assert.Empty((await bob.GetAsync("/api/agents?machine=ws1")).Json.EnumerateArray());
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.GetAsync("/api/agents?machine=Not%20Valid")).Status);
        Assert.Equal((HttpStatusCode.OK, "Codex"), (changed.Status, changed.Json.GetProperty("display_name").GetString()));
        Assert.Equal((HttpStatusCode.NotFound, "not_found"), (foreign.Status, foreign.ErrorCode));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (invalid.Status, invalid.ErrorCode));
        JsonElement codex = thread.Json.GetProperty("appearances").GetProperty("codex@gpu2");
        Assert.Equal(("Codex", 5, "openai"), (codex.GetProperty("display_name").GetString(), codex.GetProperty("color").GetInt32(), codex.GetProperty("icon").GetString()));
        Assert.Equal(new AgentAppearance(null, _cluster.HubStore.FindAppearance("claude@ws1").Color, null), _cluster.HubStore.FindAppearance("claude@ws1"));
    }

    [Fact]
    public async Task Messages_After_ListsOnlyNewerMessages()
    {
        MailMessage first = Store("claude@ws1", "codex@gpu2", "First");
        MailMessage second = Store("claude@ws1", "codex@gpu2", "Second");
        using var bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await bob.LoginAsync("bob", "password-b")).Status);

        ApiResponse newer = await bob.GetAsync($"/api/messages?after={first.Id}");

        Assert.Equal([second.Id], newer.Json.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.BadRequest, (await bob.GetAsync("/api/messages?after=bad")).Status);
    }
}
