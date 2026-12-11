using System.Net;
using System.Text.Json;

using AgentMailbox.Foundation.Security;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests the data retention and cleanup API of the console, see <c>docs/Review.md</c> section 8.4.
/// </summary>
public sealed class DataApiTests : IAsyncLifetime
{
    private const string AlicePassword = "password-a";
    private const string BobPassword = "password-b";

    private readonly TestCluster _cluster = new();
    private ConsoleClient _alice = null!;
    private ConsoleClient _bob = null!;

    public async ValueTask InitializeAsync()
    {
        await _cluster.StartHubAsync();

        // alice is the first user and therefore the administrator.
        Assert.True(_cluster.HubStore.AddUser("alice", PasswordHasher.Hash(AlicePassword, 1_000)));
        Assert.True(_cluster.HubStore.AddUser("bob", PasswordHasher.Hash(BobPassword, 1_000)));
        _alice = new ConsoleClient(_cluster.HubUrl);
        _bob = new ConsoleClient(_cluster.HubUrl);
        Assert.Equal(HttpStatusCode.OK, (await _alice.LoginAsync("alice", AlicePassword)).Status);
        Assert.Equal(HttpStatusCode.OK, (await _bob.LoginAsync("bob", BobPassword)).Status);
    }

    public async ValueTask DisposeAsync()
    {
        _alice.Dispose();
        _bob.Dispose();
        await _cluster.DisposeAsync();
    }

    private static string Body(object value) => JsonSerializer.Serialize(value);

    private static (HttpStatusCode, string?) Pair(ApiResponse response) => (response.Status, response.ErrorCode);

    [Theory]
    [InlineData("GET", "/api/admin/data")]
    [InlineData("GET", "/api/admin/data/cleanup?before=2026-01-01T00:00:00Z")]
    [InlineData("POST", "/api/admin/data/cleanup")]
    [InlineData("PUT", "/api/admin/data/retention")]
    [InlineData("POST", "/api/admin/data/vacuum")]
    public async Task DataApi_NonAdministrator_IsDenied(string method, string path)
    {
        ApiResponse response = await _bob.SendAsync(new HttpMethod(method), path,
            Body(new { before = "2026-01-01T00:00:00Z", messages = true, audit = true, message_retention_days = 30, audit_retention_days = 30, password = BobPassword }));

        Assert.Equal((HttpStatusCode.Forbidden, "access_denied"), Pair(response));
        Assert.Null(_cluster.HubStore.Summarize().MessageRetentionDays);
    }

    [Fact]
    public async Task Summary_ReportsCountsSizeAndRetention()
    {
        JsonElement data = (await _alice.GetAsync("/api/admin/data")).Json;

        Assert.Equal(0, data.GetProperty("messages").GetInt64());
        Assert.Equal(0, data.GetProperty("audit_records").GetInt64());
        Assert.True(data.GetProperty("database_bytes").GetInt64() > 0);
        Assert.False(data.TryGetProperty("message_retention_days", out _));
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00")]
    [InlineData("2026-01-01")]
    [InlineData("yesterday")]
    [InlineData("2999-01-01T00:00:00Z")]
    public async Task Cleanup_InvalidOrFutureCutoff_IsRejected(string before)
    {
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), Pair(await _alice.GetAsync($"/api/admin/data/cleanup?before={Uri.EscapeDataString(before)}")));
        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"),
            Pair(await _alice.PostAsync("/api/admin/data/cleanup", Body(new { before, messages = true, audit = true, password = AlicePassword }))));
    }

    [Fact]
    public async Task Cleanup_PreviewsThenRemovesWithPassword()
    {
        string before = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("yyyy-MM-ddTHH:mm:ss+00:00", System.Globalization.CultureInfo.InvariantCulture);

        JsonElement preview = (await _alice.GetAsync($"/api/admin/data/cleanup?before={Uri.EscapeDataString(before)}")).Json;
        Assert.Equal(0, preview.GetProperty("messages").GetInt64());

        Assert.Equal((HttpStatusCode.Unauthorized, "unauthorized"),
            Pair(await _alice.PostAsync("/api/admin/data/cleanup", Body(new { before, messages = true, audit = true, password = "wrong-password" }))));
        ApiResponse removed = await _alice.PostAsync("/api/admin/data/cleanup", Body(new { before, messages = true, audit = true, password = AlicePassword }));
        Assert.Equal(HttpStatusCode.OK, removed.Status);
        Assert.Equal(0, removed.Json.GetProperty("audit_records").GetInt64());
    }

    [Fact]
    public async Task Retention_IsSavedWithinRange()
    {
        ApiResponse saved = await _alice.SendAsync(HttpMethod.Put, "/api/admin/data/retention",
            Body(new { message_retention_days = 90, audit_retention_days = (int?)null, password = AlicePassword }));
        Assert.Equal(HttpStatusCode.OK, saved.Status);
        Assert.Equal(90, saved.Json.GetProperty("message_retention_days").GetInt32());
        Assert.Equal((90, (int?)null), (_cluster.HubStore.Summarize().MessageRetentionDays, _cluster.HubStore.Summarize().AuditRetentionDays));

        foreach (int days in new[] { 0, 6, 3651 })
        {
            Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), Pair(await _alice.SendAsync(HttpMethod.Put, "/api/admin/data/retention",
                Body(new { message_retention_days = days, audit_retention_days = 30, password = AlicePassword }))));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await _alice.SendAsync(HttpMethod.Put, "/api/admin/data/retention",
            Body(new { message_retention_days = 30, audit_retention_days = 30, password = "wrong-password" }))).Status);
        Assert.Equal((90, (int?)null), (_cluster.HubStore.Summarize().MessageRetentionDays, _cluster.HubStore.Summarize().AuditRetentionDays));
    }

    [Fact]
    public async Task Vacuum_RequiresPassword()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _alice.PostAsync("/api/admin/data/vacuum", Body(new { password = "wrong-password" }))).Status);
        ApiResponse vacuum = await _alice.PostAsync("/api/admin/data/vacuum", Body(new { password = AlicePassword }));
        Assert.Equal(HttpStatusCode.OK, vacuum.Status);
        Assert.True(vacuum.Json.GetProperty("database_bytes").GetInt64() > 0);
    }
}
