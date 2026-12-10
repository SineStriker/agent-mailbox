using System.Net;
using System.Text.Json;

namespace AgentMailbox.IntegrationTests;

/// <summary>
/// A response of the console API.
/// </summary>
/// <param name="Status">The status code.</param>
/// <param name="Body">The body text.</param>
/// <param name="SetCookie">The joined <c>Set-Cookie</c> headers, or <see langword="null"/>.</param>
internal sealed record ApiResponse(HttpStatusCode Status, string Body, string? SetCookie)
{
    /// <summary>
    /// The parsed JSON body.
    /// </summary>
    public JsonElement Json => JsonDocument.Parse(Body).RootElement;

    /// <summary>
    /// The <c>code</c> property of an error body.
    /// </summary>
    public string? ErrorCode => Json.GetProperty("code").GetString();
}
