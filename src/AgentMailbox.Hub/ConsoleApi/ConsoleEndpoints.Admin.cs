using System.Globalization;

using AgentMailbox.Foundation.Security;
using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Authentication;
using AgentMailbox.Hub.Relay;
using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Messages;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The message, password and administration API of the console, specified in <c>docs/Review.md</c> section 8.1.
/// </summary>
/// <remarks>
/// Every request under <c>/api/admin</c> checks the role of the user in the database, because the role can
/// change in another process. Every change made by an administrator requires the password of the
/// administrator in the request body, independently of the session.
/// </remarks>
internal static partial class ConsoleEndpoints
{
    /// <summary>
    /// The default number of entries of a list.
    /// </summary>
    public const int DefaultLimit = 50;

    /// <summary>
    /// The largest number of entries of a list.
    /// </summary>
    public const int MaxLimit = 200;

    /// <summary>
    /// The default number of messages of a page of a conversation, see <c>docs/Review.md</c> section 8.5.
    /// </summary>
    public const int DefaultThreadPage = 100;

    /// <summary>
    /// The largest number of characters of the body preview in the list of conversations.
    /// </summary>
    public const int PreviewLength = 200;

    private static void MapAdminApi(RouteGroupBuilder admin)
    {
        admin.AddEndpointFilter(RequireAdminAsync);
        admin.MapGet("/users", ListUsers);
        admin.MapPost("/users", AddUserAsync);
        admin.MapPost("/users/{name}/password", ResetPasswordAsync);
        admin.MapPost("/users/{name}/remove", RemoveUserAsync);
        admin.MapPut("/users/{name}", PutUserProfileAsync);
        admin.MapPost("/users/{name}/role", SetRoleAsync).AddEndpointFilter(RequireRootAsync);
        admin.MapPost("/users/{name}/enabled", SetEnabledAsync);
        admin.MapGet("/machines", ListAllMachines);
        admin.MapPost("/machines", AddMachineAsync).AddEndpointFilter(RequireRootAsync);
        admin.MapPost("/machines/{id}/token", ReplaceTokenAsync).AddEndpointFilter(RequireRootAsync);
        admin.MapPost("/machines/{id}/remove", RemoveMachineAsync).AddEndpointFilter(RequireRootAsync);
        admin.MapPost("/machines/{id}/owners", AddOwnerAsync);
        admin.MapPost("/machines/{id}/owners/{user}/remove", RemoveOwnerAsync);
        admin.MapGet("/audit", ListAudit);
        MapSettingsApi(admin);
        MapDataApi(admin);
    }

    private static async ValueTask<object?> RequireAdminAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        if (!UserRole.IsAdministrator(http.RequestServices.GetRequiredService<HubStore>().FindRole(User(http))))
        {
            return Error(StatusCodes.Status403Forbidden, ErrorCodes.AccessDenied, "This page requires an administrator.");
        }

        return await next(context);
    }

    /// <summary>
    /// Restricts an endpoint to the root, see <c>docs/Review.md</c> section 8.1.
    /// </summary>
    private static async ValueTask<object?> RequireRootAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        HttpContext http = context.HttpContext;
        if (http.RequestServices.GetRequiredService<HubStore>().FindRole(User(http)) != UserRole.Root)
        {
            return Error(StatusCodes.Status403Forbidden, ErrorCodes.AccessDenied, "This action requires the root.");
        }

        return await next(context);
    }

    private static bool IsAdmin(HttpContext http, HubStore store) => UserRole.IsAdministrator(store.FindRole(User(http)));

    private static IResult ListMessages(HttpContext http, HubStore store, string? machine, string? q, int? offset, int? limit, string? after)
    {
        if (machine is not null && !Identifier.IsValid(machine))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "machine is not a valid identifier.");
        }

        if (after is not null && !MessageId.IsValid(after))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "after is not a valid message identifier.");
        }

        if (InvalidPage(offset, limit, out int skip, out int count) is { } invalid)
        {
            return invalid;
        }

        string? visibleTo = IsAdmin(http, store) ? null : User(http);
        (IReadOnlyList<StoredMessage> items, int total) = store.QueryMessages(visibleTo, machine, string.IsNullOrEmpty(q) ? null : q, skip, count, after);
        var page = new MessagePage([.. items.Select(message => ToEntry(message, withBody: false))], total);
        return Results.Json(page, ConsoleJsonContext.Default.MessagePage);
    }

    private static IResult ListThreads(HttpContext http, HubStore store, string? machine, string? q, int? offset, int? limit)
    {
        if (machine is not null && !Identifier.IsValid(machine))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "machine is not a valid identifier.");
        }

        if (InvalidPage(offset, limit, out int skip, out int count) is { } invalid)
        {
            return invalid;
        }

        string? visibleTo = IsAdmin(http, store) ? null : User(http);
        (IReadOnlyList<StoredThreadSummary> items, int total) = store.QueryThreads(visibleTo, machine, string.IsNullOrEmpty(q) ? null : q, skip, count);
        var page = new ThreadPage([.. items.Select(thread => new ThreadEntry(
            thread.Thread,
            thread.Subject,
            thread.Starter,
            thread.Messages,
            thread.Last.Message.From.ToString(),
            thread.LastAppearance,
            thread.Last.SubmittedAt,
            Preview(thread.Last.Message.Body)))], total);
        return Results.Json(page, ConsoleJsonContext.Default.ThreadPage);
    }

    private static IResult GetThread(HttpContext http, string id, HubStore store, int? offset, int? limit, string? at)
    {
        int count = limit ?? DefaultThreadPage;
        if (count is < 1 or > MaxLimit)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, string.Create(CultureInfo.InvariantCulture, $"limit must be between 1 and {MaxLimit}."));
        }

        if (offset < 0)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "offset must not be negative.");
        }

        StoredThread? thread = MessageId.IsValid(id) && (at is null || MessageId.IsValid(at))
            ? store.FindThread(id, IsAdmin(http, store) ? null : User(http), offset, count, at)
            : null;
        return thread is null
            ? Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Conversation {id} does not exist, has no message that involves a machine of this user, or does not contain the requested message.")
            : Results.Json(
                new ThreadView(
                    thread.Thread,
                    thread.Subject,
                    thread.Starter,
                    thread.Appearances,
                    [.. thread.Messages.Select(message => ToEntry(message, withBody: true))],
                    thread.Offset,
                    thread.Total,
                    thread.Previous is null ? null : ToEntry(thread.Previous, withBody: true),
                    [.. thread.Originals.Select(message => ToEntry(message, withBody: true))],
                    thread.Hidden),
                ConsoleJsonContext.Default.ThreadView);
    }

    /// <summary>
    /// Returns the beginning of a body for the list of conversations, at most <see cref="PreviewLength"/> characters
    /// without a split surrogate pair, with line breaks replaced by spaces.
    /// </summary>
    internal static string Preview(string body)
    {
        string text = body.ReplaceLineEndings(" ").Trim();
        if (text.Length <= PreviewLength)
        {
            return text;
        }

        int end = char.IsHighSurrogate(text[PreviewLength - 1]) ? PreviewLength - 1 : PreviewLength;
        return text[..end];
    }

    private static IResult GetMessage(HttpContext http, string id, HubStore store)
    {
        StoredMessage? message = MessageId.IsValid(id) ? store.FindMessage(id, IsAdmin(http, store) ? null : User(http)) : null;
        return message is null
            ? Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Message {id} does not exist or does not involve a machine of this user.")
            : Results.Json(ToEntry(message, withBody: true), ConsoleJsonContext.Default.MessageEntry);
    }

    private static async Task<IResult> PutProfileAsync(HttpContext http, HubStore store, ILoggerFactory loggers)
    {
        (DisplayNameRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.DisplayNameRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (UserProfileRules.ValidateDisplayName(request.DisplayName) is { } reason)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, reason);
        }

        store.SetDisplayName(User(http), request.DisplayName);
        Log(http, loggers, "{User} changed their display name", User(http));
        return Results.Json(new DisplayNameRequest(request.DisplayName), ConsoleJsonContext.Default.DisplayNameRequest);
    }

    private static async Task<IResult> ChangePasswordAsync(HttpContext http, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (ChangePasswordRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.ChangePasswordRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (CheckNewPassword(request.NewPassword) is { } weak)
        {
            return weak;
        }

        // The session store ends every session of a user whose password changed, including this one.
        store.SetPassword(User(http), PasswordHasher.Hash(request.NewPassword));
        Log(http, loggers, "{User} changed their password", User(http));
        return Results.NoContent();
    }

    private static IResult ListUsers(HubStore store)
    {
        ILookup<string, string> owned = store.ListOwners().ToLookup(owner => owner.User, owner => owner.Machine, StringComparer.Ordinal);
        IReadOnlyList<UserEntry> users = store.ListUserRecords().Select(user => Entry(user, owned[user.Name])).ToList();
        return Results.Json(users, ConsoleJsonContext.Default.IReadOnlyListUserEntry);
    }

    private static UserEntry Entry(StoredUser user, IEnumerable<string> machines) =>
        new(user.Name, user.Role, user.CreatedAt, [.. machines], user.DisplayName, user.Group, user.Note, user.Enabled);

    private static IResult UserResult(HubStore store, string name) =>
        Results.Json(Entry(store.FindUser(name)!, store.OwnedMachines(name)), ConsoleJsonContext.Default.UserEntry);

    private static IResult? MissingUser(HubStore store, string name) =>
        Identifier.IsValid(name) && store.FindRole(name) is not null
            ? null
            : Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"User {name} does not exist.");

    private static async Task<IResult> PutUserProfileAsync(HttpContext http, string name, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (UserProfileRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.UserProfileRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (name != User(http) && ProtectedUser(http, store, name, "change the profile of") is { } protectedUser)
        {
            return protectedUser;
        }

        if (MissingUser(store, name) is { } missing)
        {
            return missing;
        }

        if (UserProfileRules.Validate(request.DisplayName, request.Group, request.Note) is { } reason)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, reason);
        }

        store.SetProfile(name, request.DisplayName, request.Group, request.Note);
        Log(http, loggers, "{Admin} changed the profile of {User}", User(http), name);
        return UserResult(store, name);
    }

    private static async Task<IResult> SetRoleAsync(HttpContext http, string name, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (RoleRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.RoleRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (MissingUser(store, name) is { } missing)
        {
            return missing;
        }

        // The console never sets the root: mailbox-hub user role transfers it on the hub host.
        if (request.Role is not (UserRole.Admin or UserRole.User))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"Invalid role '{request.Role}'. Use admin or user.");
        }

        if (name == User(http))
        {
            return Error(StatusCodes.Status403Forbidden, ErrorCodes.AccessDenied,
                "The root cannot change their own role in the console. Run mailbox-hub user role <user> root on the hub host to transfer the root.");
        }

        store.SetRole(name, request.Role);
        Log(http, loggers, "{Admin} set the role of {User} to {Role}", User(http), name, request.Role);
        return UserResult(store, name);
    }

    private static async Task<IResult> SetEnabledAsync(HttpContext http, string name, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (EnabledRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.EnabledRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (ProtectedUser(http, store, name, request.Enabled ? "enable" : "disable") is { } protectedUser)
        {
            return protectedUser;
        }

        if (MissingUser(store, name) is { } missing)
        {
            return missing;
        }

        store.SetEnabled(name, request.Enabled);
        Log(http, loggers, request.Enabled ? "{Admin} enabled {User}" : "{Admin} disabled {User}", User(http), name);
        return UserResult(store, name);
    }

    private static async Task<IResult> AddUserAsync(HttpContext http, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (NewUserRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.NewUserRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (!Identifier.IsValid(request.Name))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"Invalid user name '{request.Name}'. Use 1 to 32 characters from a-z, 0-9 and '-'.");
        }

        if (CheckNewPassword(request.NewPassword) is { } weak)
        {
            return weak;
        }

        if (!store.AddUser(request.Name, PasswordHasher.Hash(request.NewPassword)))
        {
            return Error(StatusCodes.Status409Conflict, ErrorCodes.AlreadyExists, $"User '{request.Name}' already exists.");
        }

        Log(http, loggers, "{Admin} added user {User}", User(http), request.Name);
        return Results.StatusCode(StatusCodes.Status201Created);
    }

    private static async Task<IResult> ResetPasswordAsync(HttpContext http, string name, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (ResetPasswordRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.ResetPasswordRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (ProtectedUser(http, store, name, "reset the password of") is { } protectedUser)
        {
            return protectedUser;
        }

        if (CheckNewPassword(request.NewPassword) is { } weak)
        {
            return weak;
        }

        store.SetPassword(name, PasswordHasher.Hash(request.NewPassword));
        Log(http, loggers, "{Admin} reset the password of {User}", User(http), name);
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveUserAsync(HttpContext http, string name, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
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

        if (ProtectedUser(http, store, name, "remove") is { } protectedUser)
        {
            return protectedUser;
        }

        store.RemoveUser(name);
        Log(http, loggers, "{Admin} removed user {User}", User(http), name);
        return Results.NoContent();
    }

    private static IResult ListAllMachines(HubStore store, ConnectionRegistry registry, HubOptions options)
    {
        IReadOnlyDictionary<string, int> pending = store.PendingReviewCounts();
        ILookup<string, string> owners = store.ListOwners().ToLookup(owner => owner.Machine, owner => owner.User, StringComparer.Ordinal);
        Func<string, string?> ssh = SshStates(store, options);
        IReadOnlyList<AdminMachineEntry> machines = store.ListMachineRecords()
            .Select(machine => new AdminMachineEntry(
                machine.Id, registry.Find(machine.Id) is not null, machine.CreatedAt, [.. owners[machine.Id]], pending.GetValueOrDefault(machine.Id), ssh(machine.Id)))
            .ToList();
        return Results.Json(machines, ConsoleJsonContext.Default.IReadOnlyListAdminMachineEntry);
    }

    /// <summary>
    /// Returns the state of the relay line of each machine, see <c>docs/Design.md</c> section 10. A machine registered
    /// with a token and without a relay line has no state.
    /// </summary>
    private static Func<string, string?> SshStates(HubStore store, HubOptions options)
    {
        IReadOnlyDictionary<string, string?> keys = store.MachineKeys();
        string[] lines;
        try
        {
            lines = AuthorizedKeysFile.ReadLines(options.AuthorizedKeysPathOrDefault);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return machine => keys.GetValueOrDefault(machine) is null ? null : AuthorizedKeysFile.Unknown;
        }

        IReadOnlyList<KeyFinding> findings = AuthorizedKeysCheck.Check(keys, options.DataDirectory, lines);
        return machine => AuthorizedKeysCheck.Summary(findings, machine);
    }

    private static async Task<IResult> AddMachineAsync(HttpContext http, HubStore store, HubOptions options, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (NewMachineRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.NewMachineRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (!Identifier.IsValid(request.Id) || request.Id == ProtocolConstants.HubMachineId)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest,
                $"Invalid machine identifier '{request.Id}'. Use 1 to 32 characters from a-z, 0-9 and '-', other than '{ProtocolConstants.HubMachineId}'.");
        }

        string? authorizedKey = null;
        string? fingerprint = null;
        if (!string.IsNullOrWhiteSpace(request.SshKey))
        {
            try
            {
                authorizedKey = AuthorizedKeyLine.Create(request.SshKey, request.Id, AuthorizedKeyLine.HubExecutablePath(), options.DataDirectory);
                fingerprint = AuthorizedKeyLine.Fingerprint(request.SshKey);
            }
            catch (FormatException ex)
            {
                return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, ex.Message);
            }
        }

        string token = MachineToken.Generate();
        if (!store.AddMachine(request.Id, MachineToken.Hash(token), fingerprint))
        {
            return Error(StatusCodes.Status409Conflict, ErrorCodes.AlreadyExists, $"Machine '{request.Id}' already exists.");
        }

        Log(http, loggers, "{Admin} registered machine {Machine}", User(http), request.Id);

        // The token of a machine on the SSH transport is never shown, because its SSH key authenticates it.
        MachineCredential credential = authorizedKey is null ? new MachineCredential(Token: token) : new MachineCredential(AuthorizedKey: authorizedKey);
        return Results.Json(credential, ConsoleJsonContext.Default.MachineCredential, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ReplaceTokenAsync(HttpContext http, string id, HubStore store, ConnectionRegistry registry,
        PasswordAuthenticator authenticator, ILoggerFactory loggers)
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

        string token = MachineToken.Generate();
        if (!Identifier.IsValid(id) || !store.ReplaceMachineToken(id, MachineToken.Hash(token)))
        {
            return Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Machine {id} does not exist.");
        }

        registry.Find(id)?.Channel.Abort();
        Log(http, loggers, "{Admin} issued a new token for machine {Machine}", User(http), id);
        return Results.Json(new MachineCredential(Token: token), ConsoleJsonContext.Default.MachineCredential);
    }

    private static async Task<IResult> RemoveMachineAsync(HttpContext http, string id, HubStore store, ConnectionRegistry registry,
        PasswordAuthenticator authenticator, ILoggerFactory loggers)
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

        if (!Identifier.IsValid(id) || !store.RemoveMachine(id))
        {
            return Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Machine {id} does not exist.");
        }

        registry.Find(id)?.Channel.Abort();
        Log(http, loggers, "{Admin} removed machine {Machine}", User(http), id);
        return Results.NoContent();
    }

    private static async Task<IResult> AddOwnerAsync(HttpContext http, string id, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (AddOwnerRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.AddOwnerRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (!store.AddOwner(id, request.User))
        {
            return Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound,
                $"Cannot make {request.User} an owner of {id}: the machine or the user does not exist, or the ownership exists.");
        }

        Log(http, loggers, "{Admin} made {User} an owner of {Machine}", User(http), request.User, id);
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveOwnerAsync(HttpContext http, string id, string user, HubStore store,
        PasswordAuthenticator authenticator, ILoggerFactory loggers)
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

        if (!store.RemoveOwner(id, user))
        {
            return Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"{user} is not an owner of {id}.");
        }

        Log(http, loggers, "{Admin} removed {User} as an owner of {Machine}", User(http), user, id);
        return Results.NoContent();
    }

    private static IResult ListAudit(HubStore store, string? machine, string? agent, string? operation, int? offset, int? limit)
    {
        if ((machine is not null && !Identifier.IsValid(machine)) || (agent is not null && !Identifier.IsValid(agent)))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "machine or agent is not a valid identifier.");
        }

        if (InvalidPage(offset, limit, out int skip, out int count) is { } invalid)
        {
            return invalid;
        }

        (IReadOnlyList<(long Id, FileAuditRecord Record)> items, int total) = store.QueryFileAudit(machine, agent, string.IsNullOrEmpty(operation) ? null : operation, skip, count);
        List<AuditEntry> records = items
            .Select(entry => new AuditEntry(entry.Id, entry.Record.At, entry.Record.Source, entry.Record.Agent, entry.Record.Target, entry.Record.Root,
                entry.Record.Operation, entry.Record.Path, entry.Record.Result, entry.Record.Sha256, entry.Record.PreviousSha256,
                entry.Record.Destination, entry.Record.WriteId))
            .ToList();
        return Results.Json(new AuditPage(records, total), ConsoleJsonContext.Default.AuditPage);
    }

    /// <summary>
    /// Verifies the password of the current user for an action.
    /// </summary>
    /// <returns>The error response, or <see langword="null"/> if the password matches.</returns>
    private static IResult? Confirm(HttpContext http, PasswordAuthenticator authenticator, string password) =>
        authenticator.Check(User(http), password) switch
        {
            LoginOutcome.Success => null,
            LoginOutcome.Locked => Error(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
                $"Too many failed attempts. Try again in {PasswordAuthenticator.LockDuration.TotalMinutes:0} minute(s)."),
            _ => Error(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthorized, "Wrong password."),
        };

    /// <summary>
    /// Rejects an action on the current user, or on a user whose rank is not strictly lower than that of the current user.
    /// </summary>
    /// <remarks>
    /// The rule keeps administrators from changing each other and keeps the root out of reach of the console, see
    /// <c>docs/Review.md</c> section 8.1.
    /// </remarks>
    private static IResult? ProtectedUser(HttpContext http, HubStore store, string name, string action)
    {
        string? role = Identifier.IsValid(name) ? store.FindRole(name) : null;
        if (role is null)
        {
            return Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"User {name} does not exist.");
        }

        if (name == User(http))
        {
            return Error(StatusCodes.Status403Forbidden, ErrorCodes.AccessDenied, $"An administrator cannot {action} their own account in the console.");
        }

        if (UserRole.Rank(store.FindRole(User(http))) <= UserRole.Rank(role))
        {
            return Error(StatusCodes.Status403Forbidden, ErrorCodes.AccessDenied,
                role == UserRole.Root
                    ? $"The console cannot {action} the root."
                    : $"Only the root can {action} an administrator.");
        }

        return null;
    }

    private static IResult? CheckNewPassword(string password) =>
        password.Length < PasswordHasher.MinimumLength
            ? Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"The password must have at least {PasswordHasher.MinimumLength} characters.")
            : null;

    /// <summary>
    /// Returns the error response of invalid paging parameters, or <see langword="null"/> with the number of records to skip and to return.
    /// </summary>
    private static IResult? InvalidPage(int? offset, int? limit, out int skip, out int count)
    {
        skip = offset ?? 0;
        count = limit ?? DefaultLimit;
        if (count is < 1 or > MaxLimit)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, string.Create(CultureInfo.InvariantCulture, $"limit must be between 1 and {MaxLimit}."));
        }

        return skip < 0 ? Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "offset must not be negative.") : null;
    }

    private static MessageEntry ToEntry(StoredMessage stored, bool withBody)
    {
        MailMessage message = stored.Message;
        return new MessageEntry(
            message.Id,
            message.Thread,
            message.InReplyTo,
            message.From.ToString(),
            [.. message.To.Select(address => address.ToString())],
            [.. message.Cc.Select(address => address.ToString())],
            message.Kind,
            message.Subject,
            message.CreatedAt,
            stored.SubmittedAt,
            [.. stored.Recipients.Select(recipient => new RecipientEntry(recipient.Address, recipient.Status, recipient.UpdatedAt))],
            withBody ? message.Body : null,
            withBody ? message.Refs : null);
    }

#pragma warning disable CA2254 // The templates are constants at every call site.
    private static void Log(HttpContext http, ILoggerFactory loggers, string template, params object[] values) =>
        loggers.CreateLogger(typeof(ConsoleEndpoints)).LogInformation(template, values);
#pragma warning restore CA2254
}
