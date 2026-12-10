using System.Net.WebSockets;

using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Hub.WebConsole;
using AgentMailbox.Protocol;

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
    public static WebApplication Create(HubOptions options, Action<ILoggingBuilder>? configureLogging = null)
    {
        DataDirectory.Create(options.DataDirectory);

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(options.Urls);
        configureLogging?.Invoke(builder.Logging);
        builder.Services.AddSingleton(new HubStore(options.DatabasePath));
        builder.Services.AddSingleton<ConnectionRegistry>();
        builder.Services.AddSingleton<Dispatcher>();
        builder.Services.AddSingleton<PolicyEvaluator>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<PasswordAuthenticator>();
        builder.Services.AddSingleton<ReviewService>();
        builder.Services.AddSingleton<ReviewFrameHandler>();
        builder.Services.AddSingleton<ConsoleSessionStore>();
        builder.Services.AddSingleton<MessageRouter>();

        WebApplication app = builder.Build();
        ConnectionRegistry sessions = app.Services.GetRequiredService<ConnectionRegistry>();
        app.Lifetime.ApplicationStopping.Register(sessions.AbortAll);
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });
        app.Map(ProtocolConstants.WebSocketPath, AcceptDaemonAsync);
        app.MapConsoleApi();
        return app;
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

        ConnectionRegistry registry = context.RequestServices.GetRequiredService<ConnectionRegistry>();
        MessageRouter router = context.RequestServices.GetRequiredService<MessageRouter>();
        ILogger logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(HubApplication));

        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
        var session = new HubSession(machineId, socket);
        HubSession? replaced = registry.Register(session);
        replaced?.Socket.Abort();
        logger.LogInformation("Machine {Machine} connected", machineId);
        try
        {
            await router.RunSessionAsync(session, context.RequestAborted);
            if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            logger.LogInformation("Machine {Machine} connection ended: {Reason}", machineId, ex.Message);
        }
        finally
        {
            registry.Unregister(session);
            logger.LogInformation("Machine {Machine} disconnected", machineId);
        }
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
