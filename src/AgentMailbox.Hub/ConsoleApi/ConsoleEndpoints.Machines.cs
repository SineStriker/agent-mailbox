using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The machine information and visibility grants of the console, specified in <c>docs/Review.md</c> section 8.1.
/// </summary>
internal static partial class ConsoleEndpoints
{
    private static void MapMachineInfoApi(RouteGroupBuilder session)
    {
        session.MapGet("/machines/{id}/info", GetMachineInfo);
        session.MapPut("/machines/{id}/viewers", PutViewersAsync);
    }

    /// <summary>
    /// Returns the information of a machine to its owners and to administrators. Other users receive 404, as for an unknown machine.
    /// </summary>
    private static IResult GetMachineInfo(HttpContext http, string id, HubStore store, MachineDirectory directory, ConnectionRegistry registry)
    {
        bool owner = Owns(http, store, id);
        if (!owner && !(IsAdmin(http, store) && Identifier.IsValid(id) && store.FindUnknownMachines([id]).Count == 0))
        {
            return MachineNotFound(id);
        }

        bool online = registry.Find(id) is not null;
        MachineDetails details = directory.Details(id) is ({ } info, DateTimeOffset reportedAt)
            ? new MachineDetails(id, online, reportedAt, info.DaemonVersion, info.Os, info.Agents, info.Roots, store.Viewers(id), owner)
            : new MachineDetails(id, online, null, null, null, [], [], store.Viewers(id), owner);
        return Results.Json(details, ConsoleJsonContext.Default.MachineDetails);
    }

    /// <summary>
    /// Replaces the machines that may see a machine. Only owners may change the grants, as for the review policy.
    /// </summary>
    private static async Task<IResult> PutViewersAsync(HttpContext http, string id, HubStore store, ILoggerFactory loggers)
    {
        if (!Owns(http, store, id))
        {
            return MachineNotFound(id);
        }

        if (RequireConfirmation(http) is { } unconfirmed)
        {
            return unconfirmed;
        }

        (ViewersRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.ViewersRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (request.Viewers.Count > AgentProfileRules.MaxViewers || request.Viewers.Any(v => !Identifier.IsValid(v)))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"viewers must be at most {AgentProfileRules.MaxViewers} machine identifiers.");
        }

        IReadOnlyList<string> unknown = store.SetViewers(id, request.Viewers);
        if (unknown.Count > 0)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, $"Unknown machines: {string.Join(", ", unknown)}.");
        }

        IReadOnlyList<string> viewers = store.Viewers(id);
        loggers.CreateLogger(typeof(ConsoleEndpoints)).LogInformation("{User} allowed [{Viewers}] to see {Machine}", User(http), string.Join(", ", viewers), id);
        return Results.Json(viewers, ConsoleJsonContext.Default.IReadOnlyListString);
    }
}
