using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Review;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Review;

using Microsoft.AspNetCore.Http.Features;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Maps the JSON API of the console, specified in <c>docs/Review.md</c> section 8.
/// </summary>
/// <remarks>
/// <para>
/// A login creates a session whose token is sent in an <c>HttpOnly</c>, <c>SameSite=Strict</c> cookie.
/// Every request other than <c>GET</c> must carry the header <see cref="CsrfHeader"/>. A cross-site
/// page cannot add that header without a CORS preflight, which the hub never approves, therefore the
/// header protects against cross-site request forgery independently of the cookie attribute.
/// </para>
/// <para>
/// Every action is checked against the ownership of the logged-in user, as required by
/// <c>docs/Design.md</c> section 7.1. A machine or an item that the user does not own is reported as not found.
/// </para>
/// </remarks>
internal static partial class ConsoleEndpoints
{
    /// <summary>
    /// The name of the session cookie.
    /// </summary>
    public const string SessionCookie = "mailbox_session";

    /// <summary>
    /// The header required on every request other than <c>GET</c>.
    /// </summary>
    public const string CsrfHeader = "X-Mailbox-Console";

    /// <summary>
    /// The error code of a request without <see cref="CsrfHeader"/>.
    /// </summary>
    public const string CsrfError = "csrf";

    /// <summary>
    /// The error code of a sensitive action in a session whose password was not entered within
    /// <see cref="ConsoleSessionStore.ConfirmationWindow"/>, see <c>docs/Review.md</c> section 8.1.
    /// </summary>
    public const string ConfirmationError = "confirmation_required";

    private const string SessionItem = "console.session";
    private const string TokenItem = "console.token";

    /// <summary>
    /// Maps the API under <c>/api</c>.
    /// </summary>
    public static void MapConsoleApi(this WebApplication app)
    {
        RouteGroupBuilder api = app.MapGroup("/api");
        api.AddEndpointFilter(CheckRequestAsync);
        api.MapPost("/login", LoginAsync);
        MapRegistrationApi(api);

        RouteGroupBuilder session = api.MapGroup("");
        session.AddEndpointFilter(RequireSessionAsync);
        session.MapPost("/logout", Logout);
        session.MapPost("/confirm", ConfirmAsync);
        session.MapGet("/sessions", ListSessions);
        session.MapPost("/sessions/{id}/remove", RemoveSession);
        session.MapGet("/session", GetSession);
        session.MapGet("/review/items", ListItems);
        session.MapPost("/review/items/{id}/approve", ApproveAsync);
        session.MapPost("/review/items/{id}/reject", RejectAsync);
        session.MapGet("/machines", ListMachines);
        session.MapGet("/machines/{id}/policy", GetPolicy);
        session.MapPut("/machines/{id}/policy", PutPolicyAsync);
        session.MapGet("/messages", ListMessages);
        session.MapGet("/messages/{id}", GetMessage);
        session.MapGet("/threads", ListThreads);
        session.MapGet("/threads/{id}", GetThread);
        MapAgentApi(session);
        session.MapPost("/password", ChangePasswordAsync);
        session.MapPut("/profile", PutProfileAsync);
        MapMachineInfoApi(session);
        MapAdminApi(session.MapGroup("/admin"));

        // An unknown API path returns a JSON error rather than the index page of the console.
        api.Map("/{**path}", () => Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "Unknown API path."));
    }

    private static async ValueTask<object?> CheckRequestAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
        {
            limit.MaxRequestBodySize = ProtocolConstants.MaxFrameBytes;
        }

        http.Response.Headers.CacheControl = "no-store";
        if (!HttpMethods.IsGet(http.Request.Method) && !http.Request.Headers.ContainsKey(CsrfHeader))
        {
            return Error(StatusCodes.Status403Forbidden, CsrfError, $"Requests other than GET require the header {CsrfHeader}.");
        }

        return await next(context);
    }

    private static async ValueTask<object?> RequireSessionAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        ConsoleSessionStore sessions = http.RequestServices.GetRequiredService<ConsoleSessionStore>();
        if (http.Request.Cookies[SessionCookie] is not { Length: > 0 } token || sessions.Find(token) is not { } session)
        {
            return Error(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthorized, "Not logged in, or the session has ended.");
        }

        // The cookie of a session without an end is renewed, because browsers cap the lifetime of a cookie.
        if (session.ExpiresAt is null)
        {
            AppendSessionCookie(http, token, session);
        }

        http.Items[SessionItem] = session;
        http.Items[TokenItem] = token;
        return await next(context);
    }

    private static async Task<IResult> LoginAsync(HttpContext http, PasswordAuthenticator authenticator, ConsoleSessionStore sessions,
        HubStore store, ILoggerFactory loggers)
    {
        (LoginRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.LoginRequest);
        if (request is null)
        {
            return invalid!;
        }

        string lifetime = request.Lifetime ?? ConsoleSessionStore.DefaultLifetime;
        if (!ConsoleSessionStore.IsLifetime(lifetime))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "lifetime must be 1d, 7d, 30d or never.");
        }

        ILogger logger = loggers.CreateLogger(typeof(ConsoleEndpoints));
        switch (authenticator.Check(request.User, request.Password))
        {
            case LoginOutcome.Locked:
                logger.LogWarning("Rejected console login of {User}: locked", request.User);
                return Error(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
                    $"Too many failed logins. Try again in {PasswordAuthenticator.LockDuration.TotalMinutes:0} minute(s).");

            case LoginOutcome.Failed:
                logger.LogWarning("Rejected console login of {User}: wrong user name or password", request.User);
                return Error(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthorized, "Wrong user name or password.");
        }

        if (sessions.Create(request.User, lifetime, http.Request.Headers.UserAgent.ToString()) is not { } created)
        {
            return Error(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthorized, "Wrong user name or password.");
        }

        AppendSessionCookie(http, created.Token, created.Session);
        logger.LogInformation("Console login of {User} for {Lifetime}", request.User, lifetime);
        return SessionResult(store, request.User);
    }

    /// <summary>
    /// Sets the session cookie, which expires with the session, or after <see cref="ConsoleSessionStore.PermanentCookieLifetime"/> for a session without an end.
    /// </summary>
    private static void AppendSessionCookie(HttpContext http, string token, ConsoleSession session)
    {
        DateTimeOffset expires = session.ExpiresAt
            ?? http.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow() + ConsoleSessionStore.PermanentCookieLifetime;
        http.Response.Cookies.Append(SessionCookie, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            // With --allow-http, a reverse proxy in front of the hub provides TLS, therefore the browser
            // reaches the console over https although the hub receives http. No forwarded header is trusted.
            Secure = http.Request.IsHttps || http.RequestServices.GetRequiredService<HubOptions>().AllowHttp,
            Path = "/",
            Expires = expires,
        });
    }

    private static async Task<IResult> ConfirmAsync(HttpContext http, ConsoleSessionStore sessions, PasswordAuthenticator authenticator)
    {
        (ConfirmRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.ConfirmRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        sessions.Confirm(Session(http));
        return Results.NoContent();
    }

    /// <summary>
    /// Returns the error response of a sensitive action if the password was not entered in the session within
    /// <see cref="ConsoleSessionStore.ConfirmationWindow"/>, or <see langword="null"/> if the action may proceed.
    /// </summary>
    private static IResult? RequireConfirmation(HttpContext http) =>
        http.RequestServices.GetRequiredService<ConsoleSessionStore>().IsConfirmed(Session(http))
            ? null
            : Error(StatusCodes.Status403Forbidden, ConfirmationError,
                $"Enter the password again: it was last entered more than {ConsoleSessionStore.ConfirmationWindow.TotalMinutes:0} minutes ago in this session.");

    private static IResult ListSessions(HttpContext http, ConsoleSessionStore sessions)
    {
        ConsoleSession current = Session(http);
        IReadOnlyList<SessionEntry> entries = sessions.List(current.User)
            .Select(session => new SessionEntry(session.Id, session.CreatedAt, session.LastSeen, session.ExpiresAt, session.Client, session.Key == current.Key))
            .ToList();
        return Results.Json(entries, ConsoleJsonContext.Default.IReadOnlyListSessionEntry);
    }

    private static IResult RemoveSession(HttpContext http, string id, ConsoleSessionStore sessions) =>
        sessions.RemoveById(User(http), id)
            ? Results.NoContent()
            : Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Session {id} does not exist.");

    private static IResult Logout(HttpContext http, ConsoleSessionStore sessions)
    {
        sessions.Remove((string)http.Items[TokenItem]!);
        http.Response.Cookies.Delete(SessionCookie, new CookieOptions { Path = "/" });
        return Results.NoContent();
    }

    private static IResult GetSession(HttpContext http, HubStore store) => SessionResult(store, User(http));

    private static IResult SessionResult(HubStore store, string user)
    {
        StoredUser? stored = store.FindUser(user);
        return Results.Json(
            new SessionInfo(user, store.OwnedMachines(user), UserRole.IsAdministrator(stored?.Role), stored?.DisplayName ?? "", stored?.Role ?? UserRole.User),
            ConsoleJsonContext.Default.SessionInfo);
    }

    private static IResult ListItems(HttpContext http, ReviewService review) =>
        Results.Json(review.ListPending(User(http)).Select(item => item.ToEntry()).ToList(), ConsoleJsonContext.Default.IReadOnlyListReviewEntry);

    private static async Task<IResult> ApproveAsync(HttpContext http, string id, ReviewService review)
    {
        if (RequireConfirmation(http) is { } unconfirmed)
        {
            return unconfirmed;
        }

        // A review item cannot be edited, see docs/Design.md section 7.1, therefore an approval carries no body.
        if (http.Request.ContentLength > 0 || http.Request.Headers.TransferEncoding.Count > 0)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "An approval takes no request body. A review item cannot be edited.");
        }

        return ToResult(await review.ApproveAsync(User(http), id, http.RequestAborted), id);
    }

    private static async Task<IResult> RejectAsync(HttpContext http, string id, ReviewService review)
    {
        if (RequireConfirmation(http) is { } unconfirmed)
        {
            return unconfirmed;
        }

        (RejectRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.RejectRequest, new RejectRequest());
        if (request is null)
        {
            return invalid!;
        }

        return ToResult(await review.RejectAsync(User(http), id, request.Comment ?? "", http.RequestAborted), id);
    }

    private static IResult ListMachines(HttpContext http, HubStore store, ReviewService review, ConnectionRegistry registry)
    {
        string user = User(http);
        Dictionary<string, int> pending = review.ListPending(user)
            .GroupBy(item => item.Machine, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        IReadOnlyList<MachineInfo> machines = store.OwnedMachines(user)
            .Select(machine => new MachineInfo(machine, registry.Find(machine) is not null, pending.GetValueOrDefault(machine)))
            .ToList();
        return Results.Json(machines, ConsoleJsonContext.Default.IReadOnlyListMachineInfo);
    }

    private static IResult GetPolicy(HttpContext http, string id, HubStore store)
    {
        if (!Owns(http, store, id))
        {
            return MachineNotFound(id);
        }

        string json = store.GetPolicy(id) ?? ReviewPolicy.AllAuto.ToJson();
        return Results.Text(json, "application/json", Encoding.UTF8);
    }

    private static async Task<IResult> PutPolicyAsync(HttpContext http, string id, HubStore store, ILoggerFactory loggers)
    {
        if (!Owns(http, store, id))
        {
            return MachineNotFound(id);
        }

        if (RequireConfirmation(http) is { } unconfirmed)
        {
            return unconfirmed;
        }

        string text;
        try
        {
            using var reader = new StreamReader(http.Request.Body, Encoding.UTF8);
            text = await reader.ReadToEndAsync(http.RequestAborted);
        }
        catch (BadHttpRequestException ex)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, ex.Message);
        }

        ReviewPolicy policy;
        try
        {
            policy = ReviewPolicy.Parse(text);
        }
        catch (FormatException ex)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, ex.Message);
        }

        string json = policy.ToJson();
        if (!store.SetPolicy(id, json))
        {
            return MachineNotFound(id);
        }

        loggers.CreateLogger(typeof(ConsoleEndpoints)).LogInformation("{User} changed the review policy of {Machine}", User(http), id);
        return Results.Text(json, "application/json", Encoding.UTF8);
    }

    private static bool Owns(HttpContext http, HubStore store, string machine) =>
        Identifier.IsValid(machine) && store.OwnedMachines(User(http)).Contains(machine, StringComparer.Ordinal);

    private static ConsoleSession Session(HttpContext http) => (ConsoleSession)http.Items[SessionItem]!;

    private static string User(HttpContext http) => Session(http).User;

    private static IResult ToResult(ReviewResult result, string id) => result.Outcome switch
    {
        ReviewOutcome.Done => Results.NoContent(),
        ReviewOutcome.NotFound => Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Review item {id} is not pending for this user."),
        ReviewOutcome.AlreadyDecided => Error(StatusCodes.Status409Conflict, ErrorCodes.AlreadyDecided, $"Review item {id} was already decided."),
        _ => Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, result.Detail ?? "Invalid request."),
    };

    private static IResult MachineNotFound(string id) =>
        Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Machine {id} does not exist or is not owned by this user.");

    private static IResult Error(int status, string code, string detail) =>
        Results.Json(new ApiError(code, detail), ConsoleJsonContext.Default.ApiError, statusCode: status);

    /// <summary>
    /// Reads the JSON body of the request.
    /// </summary>
    /// <param name="http">The request context.</param>
    /// <param name="typeInfo">The type of the body.</param>
    /// <param name="empty">The value of an empty body, or <see langword="null"/> if a body is required.</param>
    /// <returns>The body, or <see langword="null"/> and the error response.</returns>
    private static async Task<(T? Value, IResult? Error)> ReadAsync<T>(HttpContext http, JsonTypeInfo<T> typeInfo, T? empty = null)
        where T : class
    {
        if (http.Request.ContentLength == 0 && empty is not null)
        {
            return (empty, null);
        }

        try
        {
            T? value = await JsonSerializer.DeserializeAsync(http.Request.Body, typeInfo, http.RequestAborted);
            return value is null
                ? (null, Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "The request body is missing."))
                : (value, null);
        }
        catch (Exception ex) when (ex is JsonException or BadHttpRequestException)
        {
            return (null, Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"Invalid request body: {ex.Message}"));
        }
    }
}
