using System.Net;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Tests that the hub serves the console files and adds the security headers.
/// </summary>
public sealed class ConsolePageTests : IAsyncLifetime
{
    private const string IndexHtml = "<!DOCTYPE html><html><body><div id=\"app\"></div></body></html>";

    private readonly TestCluster _cluster = new();
    private readonly string _webRoot = Directory.CreateTempSubdirectory("amb-wwwroot-").FullName;
    private readonly HttpClient _http = new();

    public async ValueTask InitializeAsync()
    {
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), IndexHtml);
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "app.js"), "console.log(1)");
        Directory.CreateDirectory(Path.Combine(_webRoot, "avatars"));
        File.WriteAllText(Path.Combine(_webRoot, "avatars", "robot.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        await _cluster.StartHubAsync(_webRoot);
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _cluster.DisposeAsync();
        Directory.Delete(_webRoot, recursive: true);
    }

    private async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> GetAsync(string path)
    {
        HttpResponseMessage response = await _http.GetAsync(new Uri(new Uri(_cluster.HubUrl), path), TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), response);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/review")]
    [InlineData("/policy/ws1")]
    public async Task PagePaths_ReturnTheIndexPage(string path)
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await GetAsync(path);
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(IndexHtml, body);
            Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task Assets_AreServed()
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await GetAsync("/assets/app.js");
        using (response)
        {
            Assert.Equal((HttpStatusCode.OK, "console.log(1)"), (status, body));
        }
    }

    [Theory]
    [InlineData("/", "no-cache")]
    [InlineData("/review", "no-cache")]
    [InlineData("/index.html", "no-cache")]
    [InlineData("/avatars/robot.svg", "no-cache")]
    [InlineData("/assets/app.js", "public, max-age=31536000, immutable")]
    [InlineData("/assets/page", "no-cache")]
    public async Task ConsoleFiles_CarryCachePolicy(string path, string cacheControl)
    {
        (HttpStatusCode status, _, HttpResponseMessage response) = await GetAsync(path);
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(cacheControl, response.Headers.CacheControl?.ToString());
        }
    }

    [Theory]
    [InlineData("/api/nope")]
    [InlineData("/api/review")]
    public async Task UnknownApiPaths_Return404Json(string path)
    {
        (HttpStatusCode status, string body, HttpResponseMessage response) = await GetAsync(path);
        using (response)
        {
            Assert.Equal(HttpStatusCode.NotFound, status);
            Assert.Contains("\"code\":\"not_found\"", body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/session")]
    public async Task Responses_CarrySecurityHeaders(string path)
    {
        (_, _, HttpResponseMessage response) = await GetAsync(path);
        using (response)
        {
            string csp = string.Join(";", response.Headers.GetValues("Content-Security-Policy"));
            Assert.Contains("default-src 'self'", csp, StringComparison.Ordinal);
            Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
            Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        }
    }

    [Fact]
    public async Task FilesOutsideTheWebRoot_AreNotServed()
    {
        string secret = Path.Combine(Path.GetDirectoryName(_webRoot) ?? throw new InvalidOperationException("The web root has no parent."), "amb-secret.txt");
        File.WriteAllText(secret, "secret");
        try
        {
            (HttpStatusCode status, string body, HttpResponseMessage response) = await GetAsync("/..%2Famb-secret.txt");
            using (response)
            {
                Assert.DoesNotContain("secret", body, StringComparison.Ordinal);
                Assert.NotEqual(HttpStatusCode.InternalServerError, status);
            }
        }
        finally
        {
            File.Delete(secret);
        }
    }
}
