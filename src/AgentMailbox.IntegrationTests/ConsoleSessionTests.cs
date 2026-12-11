using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.ConsoleApi;
using AgentMailbox.Hub.Review;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the lifetimes of console sessions, the confirmation of sensitive actions and the session list, see <c>docs/Review.md</c> section 8.1.
/// </summary>
public sealed partial class ConsoleSessionTests : IAsyncLifetime
{
    private const string Password = "password-a";

    private readonly TestCluster _cluster = new();
    private readonly ShiftedTime _time = new();
    private readonly List<ConsoleClient> _clients = [];

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync(time: _time);
        _cluster.RegisterMachine("ws1");
        _cluster.RegisterMachine("gpu2");
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(Password, 1_000)));
        Assert.True(_cluster.HubStore.AddOwner("ws1", "alice"));
        Assert.True(_cluster.HubStore.SetPolicy("ws1", ReviewPolicy.Parse("""{ "outbound": { "default": "review" } }""").ToJson()));
        _cluster.StartDaemon("ws1");
        _cluster.StartDaemon("gpu2");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (ConsoleClient client in _clients)
        {
            client.Dispose();
        }

        await _cluster.DisposeAsync();
    }

    [GeneratedRegex("expires=([^;]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ExpiresPattern();

    private async Task<(ConsoleClient Client, ApiResponse Login)> LoginAsync(string? lifetime)
    {
        var client = new ConsoleClient(_cluster.HubUrl);
        _clients.Add(client);
        var body = new Dictionary<string, string> { ["user"] = "alice", ["password"] = Password };
        if (lifetime is not null)
        {
            body["lifetime"] = lifetime;
        }

        ApiResponse login = await client.PostAsync("/api/login", JsonSerializer.Serialize(body));
        return (client, login);
    }

    private static DateTimeOffset CookieExpiry(ApiResponse response) =>
        DateTimeOffset.Parse(ExpiresPattern().Match(response.SetCookie!).Groups[1].Value, CultureInfo.InvariantCulture);

    private async Task<string> HoldMessageAsync()
    {
        CliResult sent = await _cluster.MailboxAsync("ws1", "claude", "send", "--to", "codex@gpu2", "--subject", "Run", "--body", "Run it.");
        Assert.Equal(0, sent.ExitCode);
        await TestCluster.WaitUntilAsync(
            () => Task.FromResult(_cluster.Review.ListPending("alice").Any(item => item.Content.Id == sent.FirstLine)),
            "the message is held for review");
        return _cluster.Review.ListPending("alice").Single(item => item.Content.Id == sent.FirstLine).Id;
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("1d", 1)]
    [InlineData("7d", 7)]
    [InlineData("30d", 30)]
    [InlineData("never", 400)]
    public async Task Login_CookieExpiresWithChosenLifetime(string? lifetime, int days)
    {
        (_, ApiResponse login) = await LoginAsync(lifetime);

        Assert.Equal(HttpStatusCode.OK, login.Status);
        TimeSpan remaining = CookieExpiry(login) - _time.GetUtcNow();
        Assert.InRange(remaining.TotalDays, days - 0.01, days + 0.01);
    }

    [Fact]
    public async Task Login_UnknownLifetime_IsRejected()
    {
        (_, ApiResponse login) = await LoginAsync("1y");

        Assert.Equal(HttpStatusCode.BadRequest, login.Status);
        Assert.Equal("invalid_request", login.ErrorCode);
    }

    [Fact]
    public async Task Session_EndsAtItsLifetimeRegardlessOfIdleTime()
    {
        (ConsoleClient day, _) = await LoginAsync("1d");
        (ConsoleClient forever, _) = await LoginAsync("never");

        _time.Offset = TimeSpan.FromHours(23);
        Assert.Equal(HttpStatusCode.OK, (await day.GetAsync("/api/session")).Status);

        _time.Offset = TimeSpan.FromDays(365);
        Assert.Equal(HttpStatusCode.Unauthorized, (await day.GetAsync("/api/session")).Status);
        ApiResponse renewed = await forever.GetAsync("/api/session");
        Assert.Equal(HttpStatusCode.OK, renewed.Status);

        // The cookie of a permanent session is renewed on each request.
        Assert.InRange((CookieExpiry(renewed) - _time.GetUtcNow()).TotalDays, 399.99, 400.01);
    }

    [Fact]
    public async Task Approve_AfterConfirmationWindow_RequiresPassword()
    {
        (ConsoleClient client, _) = await LoginAsync("never");
        string item = await HoldMessageAsync();
        _time.Offset = ConsoleSessionStore.ConfirmationWindow + TimeSpan.FromSeconds(1);

        ApiResponse denied = await client.PostAsync($"/api/review/items/{item}/approve");
        Assert.Equal(HttpStatusCode.Forbidden, denied.Status);
        Assert.Equal(ConsoleEndpoints.ConfirmationError, denied.ErrorCode);
        Assert.Single(_cluster.Review.ListPending("alice"));

        // Viewing needs no confirmation.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/review/items")).Status);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/confirm", """{"password":"wrong-password"}""")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/review/items/{item}/approve")).Status);

        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/confirm", $$"""{"password":"{{Password}}"}""")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/review/items/{item}/approve")).Status);
    }

    [Fact]
    public async Task RejectPolicyAndViewers_AfterConfirmationWindow_RequirePassword()
    {
        (ConsoleClient client, _) = await LoginAsync("7d");
        string item = await HoldMessageAsync();
        _time.Offset = ConsoleSessionStore.ConfirmationWindow + TimeSpan.FromSeconds(1);

        ApiResponse reject = await client.PostAsync($"/api/review/items/{item}/reject");
        ApiResponse policy = await client.SendAsync(HttpMethod.Put, "/api/machines/ws1/policy", """{ "outbound": { "default": "auto" } }""");
        ApiResponse viewers = await client.SendAsync(HttpMethod.Put, "/api/machines/ws1/viewers", """{ "viewers": ["gpu2"] }""");

        Assert.All([reject, policy, viewers], response => Assert.Equal(ConsoleEndpoints.ConfirmationError, response.ErrorCode));
        Assert.Contains("review", _cluster.HubStore.GetPolicy("ws1"), StringComparison.Ordinal);
        Assert.Empty(_cluster.HubStore.Viewers("ws1"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/machines/ws1/policy")).Status);
    }

    [Fact]
    public async Task Sessions_ListsOwnSessionsAndEndsOne()
    {
        (ConsoleClient first, _) = await LoginAsync("1d");
        (ConsoleClient second, _) = await LoginAsync("never");

        JsonElement sessions = (await first.GetAsync("/api/sessions")).Json;
        Assert.Equal(2, sessions.GetArrayLength());
        JsonElement current = sessions.EnumerateArray().Single(s => s.GetProperty("current").GetBoolean());
        JsonElement other = sessions.EnumerateArray().Single(s => !s.GetProperty("current").GetBoolean());
        Assert.True(current.TryGetProperty("expires_at", out _));
        Assert.False(other.TryGetProperty("expires_at", out _));

        ApiResponse removed = await first.PostAsync($"/api/sessions/{other.GetProperty("id").GetString()}/remove");

        Assert.Equal(HttpStatusCode.NoContent, removed.Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync("/api/session")).Status);
        Assert.Equal(HttpStatusCode.OK, (await first.GetAsync("/api/session")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await first.PostAsync("/api/sessions/0123456789abcdef/remove")).Status);
    }

    [Fact]
    public async Task PasswordChange_EndsPermanentSessions()
    {
        (ConsoleClient client, _) = await LoginAsync("never");

        Assert.True(_cluster.HubStore.SetPassword("alice", PasswordHasher.Hash("password-new", 1_000)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/session")).Status);
    }
}
