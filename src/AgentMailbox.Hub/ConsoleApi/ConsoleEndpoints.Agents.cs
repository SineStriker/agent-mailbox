using AgentMailbox.Hub.Routing;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Addressing;
using AgentMailbox.Protocol.Agents;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// The agents and their appearances in the console, specified in <c>docs/Review.md</c> section 8.5.
/// </summary>
internal static partial class ConsoleEndpoints
{
    private static void MapAgentApi(RouteGroupBuilder session)
    {
        session.MapGet("/agents", ListAgents);
        session.MapPut("/agents/{address}", PutAppearanceAsync);
    }

    /// <summary>
    /// Returns the agents of the machines that the user owns, or of every machine for an administrator, optionally of one
    /// machine. An agent is listed if its daemon reports it or if it has an appearance, which every sender of a stored
    /// message has.
    /// </summary>
    private static IResult ListAgents(HttpContext http, HubStore store, MachineDirectory directory, ConnectionRegistry registry, string? machine)
    {
        if (machine is not null && !Identifier.IsValid(machine))
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "machine is not a valid identifier.");
        }

        IEnumerable<string> machines = IsAdmin(http, store)
            ? store.ListMachineRecords().Select(record => record.Id)
            : store.OwnedMachines(User(http));
        var allowed = new HashSet<string>(machines.Where(id => machine is null || id == machine), StringComparer.Ordinal);
        var profiles = new SortedDictionary<string, ReportedAgent?>(StringComparer.Ordinal);
        foreach (string id in allowed)
        {
            if (directory.Details(id) is ({ } info, _))
            {
                foreach (ReportedAgent agent in info.Agents)
                {
                    profiles[$"{agent.Name}@{id}"] = agent;
                }
            }
        }

        foreach (string address in store.AppearanceAddresses())
        {
            if (AgentAddress.TryParse(address) is { } parsed && allowed.Contains(parsed.Machine))
            {
                profiles.TryAdd(address, null);
            }
        }

        var active = new Dictionary<string, IReadOnlyDictionary<string, DateTimeOffset>>(StringComparer.Ordinal);
        var agents = new List<AgentEntry>(profiles.Count);
        foreach ((string address, ReportedAgent? profile) in profiles)
        {
            AgentAddress parsed = AgentAddress.Parse(address);
            if (!active.TryGetValue(parsed.Machine, out IReadOnlyDictionary<string, DateTimeOffset>? times))
            {
                times = store.LastActive(parsed.Machine);
                active[parsed.Machine] = times;
            }

            agents.Add(new AgentEntry(
                address,
                parsed.Machine,
                registry.Find(parsed.Machine) is not null,
                store.FindAppearance(address),
                profile is null ? null : profile with { LastActive = null },
                times.TryGetValue(parsed.Agent, out DateTimeOffset at) ? at : null));
        }

        return Results.Json<IReadOnlyList<AgentEntry>>(agents, ConsoleJsonContext.Default.IReadOnlyListAgentEntry);
    }

    /// <summary>
    /// Replaces the appearance of an agent. Only the owners of the machine of the agent and administrators may change it,
    /// because a display name can imitate another agent.
    /// </summary>
    private static async Task<IResult> PutAppearanceAsync(HttpContext http, string address, HubStore store, ILoggerFactory loggers)
    {
        if (AgentAddress.TryParse(address) is not { } parsed
            || !(Owns(http, store, parsed.Machine) || (IsAdmin(http, store) && store.FindUnknownMachines([parsed.Machine]).Count == 0)))
        {
            return Error(StatusCodes.Status404NotFound, ErrorCodes.NotFound, $"Agent {address} is unknown or not on a machine of this user.");
        }

        (AppearanceRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.AppearanceRequest);
        if (request is null)
        {
            return invalid!;
        }

        (AgentAppearance? appearance, string? reason) = AgentAppearanceRules.Normalize(request.DisplayName, request.Color, request.Icon);
        if (appearance is null)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, reason!);
        }

        string canonical = parsed.ToString();
        store.SetAppearance(canonical, appearance);
        Log(http, loggers, "{User} changed the appearance of {Agent}", User(http), canonical);
        return Results.Json(appearance, ConsoleJsonContext.Default.AgentAppearance);
    }
}
