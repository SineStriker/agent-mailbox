using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Maps registration and the hub settings, see <c>docs/Review.md</c> section 8.1.
/// </summary>
internal static partial class ConsoleEndpoints
{
    private static void MapRegistrationApi(RouteGroupBuilder api)
    {
        api.MapGet("/register", GetRegistration);
        api.MapPost("/register", RegisterAsync);
    }

    private static void MapSettingsApi(RouteGroupBuilder admin)
    {
        admin.MapGet("/settings", GetSettings);
        admin.MapPut("/settings", PutSettingsAsync).AddEndpointFilter(RequireRootAsync);
    }

    private static IResult GetRegistration(HubStore store)
    {
        bool first = store.HasNoUsers();
        return Results.Json(new RegistrationStatus(first || store.RegistrationAllowed(), first), ConsoleJsonContext.Default.RegistrationStatus);
    }

    private static async Task<IResult> RegisterAsync(HttpContext http, HubStore store, RegistrationLimiter limiter, ILoggerFactory loggers)
    {
        (RegisterRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.RegisterRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (!Identifier.IsValid(request.Name))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"Invalid user name '{request.Name}'. Use 1 to 32 characters from a-z, 0-9 and '-'.");
        }

        if (CheckNewPassword(request.Password) is { } weak)
        {
            return weak;
        }

        // A closed registration is rejected before the limit and the hash, which cost the hub nothing then.
        // Register checks again, because an administrator may change the setting in the meantime.
        if (!store.HasNoUsers() && !store.RegistrationAllowed())
        {
            return RegistrationClosed();
        }

        if (!limiter.TryAcquire())
        {
            return Error(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited, "Too many registrations. Try again in a minute.");
        }

        switch (store.Register(request.Name, PasswordHasher.Hash(request.Password)))
        {
            case RegistrationOutcome.Root:
                Log(http, loggers, "User {User} registered as the first user and root", request.Name);
                return Results.Json(new RegisterResult(true), ConsoleJsonContext.Default.RegisterResult, statusCode: StatusCodes.Status201Created);

            case RegistrationOutcome.User:
                Log(http, loggers, "User {User} registered", request.Name);
                return Results.Json(new RegisterResult(false), ConsoleJsonContext.Default.RegisterResult, statusCode: StatusCodes.Status201Created);

            case RegistrationOutcome.Exists:
                return Error(StatusCodes.Status409Conflict, ErrorCodes.AlreadyExists, $"User '{request.Name}' already exists.");

            default:
                return RegistrationClosed();
        }
    }

    private static IResult RegistrationClosed() =>
        Error(StatusCodes.Status403Forbidden, ErrorCodes.AccessDenied, "Registration is not allowed. Ask an administrator for an account.");

    private static IResult GetSettings(HubStore store) =>
        Results.Json(new HubSettings(store.RegistrationAllowed()), ConsoleJsonContext.Default.HubSettings);

    private static async Task<IResult> PutSettingsAsync(HttpContext http, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (SettingsRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.SettingsRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        store.SetRegistrationAllowed(request.Registration);
        Log(http, loggers, "{Admin} set registration to {Allowed}", User(http), request.Registration ? "allowed" : "not allowed");
        return Results.Json(new HubSettings(store.RegistrationAllowed()), ConsoleJsonContext.Default.HubSettings);
    }
}
