using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.ConsoleApi;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Transport;

using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Primitives;

namespace AgentMailbox.Hub;

/// <summary>
/// Builds the ASP.NET Core application of the hub.
/// </summary>
internal static class HubApplication
{
    /// <summary>
    /// Creates the hub application for <paramref name="options"/>. The caller starts and disposes the application.
    /// </summary>
    /// <param name="options">The hub settings.</param>
    /// <param name="configureLogging">Adjusts logging, for example to silence tests. Optional.</param>
    /// <param name="time">The clock. Default: <see cref="TimeProvider.System"/>. Tests pass a clock that they can advance.</param>
    public static WebApplication Create(HubOptions options, Action<ILoggingBuilder>? configureLogging = null, TimeProvider? time = null)
    {
        if (options.Validate() is { } violation)
        {
            throw new InvalidOperationException(violation);
        }

        DataDirectory.Create(options.DataDirectory);

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            WebRootPath = options.WebRoot ?? HubOptions.DefaultWebRoot,
        });
        builder.WebHost.UseUrls(options.Urls);
        if (options.CertificatePath is not null && options.KeyPath is not null)
        {
            // The slim builder omits HTTPS support. The certificate is loaded once, at startup.
            X509Certificate2 certificate = TlsCertificate.LoadPem(options.CertificatePath, options.KeyPath);
            builder.WebHost.UseKestrelHttpsConfiguration();
            builder.WebHost.ConfigureKestrel(kestrel => kestrel.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
        }

        configureLogging?.Invoke(builder.Logging);
        builder.Services.AddSingleton(options);
        // The container must own the database connection to dispose it when the hub shuts down.
        builder.Services.AddSingleton(_ => new HubStore(options.DatabasePath));
        builder.Services.AddSingleton<ConnectionRegistry>();
        builder.Services.AddSingleton<Dispatcher>();
        builder.Services.AddSingleton<PolicyEvaluator>();
        builder.Services.AddSingleton(time ?? TimeProvider.System);
        builder.Services.AddSingleton<PasswordAuthenticator>();
        builder.Services.AddSingleton<ReviewService>();
        builder.Services.AddSingleton<ReviewFrameHandler>();
        builder.Services.AddSingleton<ConsoleSessionStore>();
        builder.Services.AddSingleton<RegistrationLimiter>();
        builder.Services.AddSingleton<FileRequestSender>();
        builder.Services.AddSingleton<FileReviewService>();
        builder.Services.AddHostedService<FileWriteExpiryService>();
        builder.Services.AddHostedService<RelaySocketListener>();
        builder.Services.AddHostedService<ReviewNotifier>();
        builder.Services.AddHostedService<RetentionService>();
        builder.Services.AddSingleton<FileRouter>();
        builder.Services.AddSingleton<MachineDirectory>();
        builder.Services.AddSingleton<MessageRouter>();

        WebApplication app = builder.Build();
        ConnectionRegistry sessions = app.Services.GetRequiredService<ConnectionRegistry>();
        app.Lifetime.ApplicationStopping.Register(sessions.AbortAll);
        app.Use(AddSecurityHeaders);
        var consoleFiles = new StaticFileOptions { OnPrepareResponse = SetConsoleCacheHeaders };
        app.UseStaticFiles(consoleFiles);
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        app.Map(ProtocolConstants.WebSocketPath, AcceptDaemonAsync);
        app.MapConsoleApi();

        // The console is a single-page application. Paths without a file extension that match no
        // endpoint, such as /review, return its index page. ConsoleEndpoints maps unknown API paths
        // to 404, therefore those are never answered with the page.
        app.MapFallbackToFile("index.html", consoleFiles);
        return app;
    }

    /// <summary>
    /// Adds the security headers of the console to every response.
    /// </summary>
    /// <remarks>
    /// The content security policy allows scripts and styles only from the hub. Message bodies under
    /// review are untrusted and the console renders them as text, so the policy is a second barrier
    /// against script injection. <c>frame-ancestors 'none'</c> prevents clickjacking of review actions.
    /// </remarks>
    private static Task AddSecurityHeaders(HttpContext context, Func<Task> next)
    {
        IHeaderDictionary headers = context.Response.Headers;
        headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        return next();
    }

    /// <summary>
    /// Sets the cache policy of a console file.
    /// </summary>
    /// <remarks>
    /// Files under <c>/assets/</c> carry a content hash in their names and never change, therefore they
    /// are cached for a year. The index page and every other file are revalidated before each use, so a
    /// browser loads the page of the current version after the hub is updated.
    /// </remarks>
    private static void SetConsoleCacheHeaders(StaticFileResponseContext context)
    {
        bool hashed = context.Context.Request.Path.StartsWithSegments("/assets", StringComparison.Ordinal)
            && !string.Equals(context.File.Name, "index.html", StringComparison.Ordinal);
        context.Context.Response.Headers.CacheControl = hashed ? "public, max-age=31536000, immutable" : "no-cache";
    }

    private static async Task AcceptDaemonAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        string expectedVersion = ProtocolConstants.ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (context.Request.Headers[ProtocolConstants.ProtocolVersionHeader] != expectedVersion)
        {
            context.Response.StatusCode = StatusCodes.Status426UpgradeRequired;
            return;
        }

        HubStore store = context.RequestServices.GetRequiredService<HubStore>();
        string? token = ReadBearerToken(context.Request.Headers.Authorization);
        string? machineId = token is null ? null : store.FindMachineByTokenHash(MachineToken.Hash(token));
        if (machineId is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
        await using var channel = new WebSocketFrameChannel(socket);
        await SessionHost.RunAsync(context.RequestServices, new HubSession(machineId, channel), "WebSocket", async () =>
        {
            if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
        }, context.RequestAborted);
    }

    private static string? ReadBearerToken(StringValues header)
    {
        const string prefix = "Bearer ";
        string? value = header.Count == 1 ? header[0] : null;
        if (value is null || !value.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }

        string token = value[prefix.Length..].Trim();
        return token.Length == 0 ? null : token;
    }
}
