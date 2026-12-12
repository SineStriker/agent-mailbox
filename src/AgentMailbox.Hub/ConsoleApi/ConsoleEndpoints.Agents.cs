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
    /// Returns the agents of the machines that the user owns, or of every machine for an administrator. An agent is
    /// listed if its daemon reports it or if it has an appearance, which every sender of a stored message has.
    /// </summary>
    private static IResult ListAgents(HttpContext http, HubStore store, MachineDirectory directory)
    {
        IEnumerable<string> machines = IsAdmin(http, store)
            ? store.ListMachineRecords().Select(machine => machine.Id)
            : store.OwnedMachines(User(http));
        var descriptions = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        var allowed = new HashSet<string>(machines, StringComparer.Ordinal);
        foreach (string machine in allowed)
        {
            if (directory.Details(machine) is ({ } info, _))
            {
                foreach (ReportedAgent agent in info.Agents)
                {
                    descriptions[$"{agent.Name}@{machine}"] = agent.Description;
                }
            }
        }

        foreach (string address in store.AppearanceAddresses())
        {
            if (AgentAddress.TryParse(address) is { } parsed && allowed.Contains(parsed.Machine))
            {
                descriptions.TryAdd(address, null);
            }
        }

        IReadOnlyList<AgentEntry> agents = [.. descriptions.Select(pair => new AgentEntry(pair.Key, store.FindAppearance(pair.Key), pair.Value))];
        return Results.Json(agents, ConsoleJsonContext.Default.IReadOnlyListAgentEntry);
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
