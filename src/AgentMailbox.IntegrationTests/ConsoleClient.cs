using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;

using AgentMailbox.Daemon.HubConnection;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// Calls the console API of a test hub with its own cookie jar, as a browser would.
/// </summary>
internal sealed class ConsoleClient : IDisposable
{
    private readonly HttpClient _http;

    /// <summary>
    /// Initializes a client for the hub at <paramref name="hubUrl"/>.
    /// </summary>
    /// <param name="hubUrl">The URL of the hub.</param>
    /// <param name="trusted">The certificates that the hub certificate must chain to, or <see langword="null"/> for the trust store of the system.</param>
    public ConsoleClient(string hubUrl, X509Certificate2Collection? trusted = null)
    {
        Cookies = new CookieContainer();
        var handler = new HttpClientHandler { CookieContainer = Cookies };
        if (trusted is not null)
        {
            handler.ServerCertificateCustomValidationCallback = (_, certificate, chain, errors) =>
                HubCertificateValidator.Validate(trusted, certificate, chain, errors);
        }

        _http = new HttpClient(handler) { BaseAddress = new Uri(hubUrl) };
    }

    /// <summary>
    /// The cookies of the client.
    /// </summary>
    public CookieContainer Cookies { get; }

    /// <summary>
    /// Logs in and returns the response.
    /// </summary>
    public Task<ApiResponse> LoginAsync(string user, string password) =>
        SendAsync(HttpMethod.Post, "/api/login", JsonSerializer.Serialize(new Dictionary<string, string> { ["user"] = user, ["password"] = password }));

    /// <summary>
    /// Sends a request. Requests other than GET carry the CSRF header unless <paramref name="csrf"/> is <see langword="false"/>.
    /// </summary>
    public async Task<ApiResponse> SendAsync(HttpMethod method, string path, string? json = null, bool csrf = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (csrf && method != HttpMethod.Get)
        {
            request.Headers.Add("X-Mailbox-Console", "1");
        }

        using HttpResponseMessage response = await _http.SendAsync(request, TestContext.Current.CancellationToken);
        string body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        string? setCookie = response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values) ? string.Join("; ", values) : null;
        return new ApiResponse(response.StatusCode, body, setCookie);
    }

    /// <summary>
    /// Sends a GET request.
    /// </summary>
    public Task<ApiResponse> GetAsync(string path) => SendAsync(HttpMethod.Get, path);

    /// <summary>
    /// Sends a POST request with the CSRF header.
    /// </summary>
    public Task<ApiResponse> PostAsync(string path, string? json = null) => SendAsync(HttpMethod.Post, path, json);

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();
}
