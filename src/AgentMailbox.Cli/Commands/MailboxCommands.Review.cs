using System.CommandLine;
using System.Text.Json;

using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Review;
using AgentMailbox.Protocol.Serialization;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Implements <c>mailbox review</c>, the terminal review commands specified in <c>docs/Review.md</c> section 7.
/// </summary>
/// <remarks>
/// Each command reads the password of the hub user from the terminal and sends it with every request.
/// No session or credential outlives the process.
/// </remarks>
internal sealed partial class MailboxCommands
{
    /// <summary>
    /// The time without input after which the interactive review exits, as specified in <c>docs/Review.md</c> section 7.
    /// </summary>
    internal static readonly TimeSpan InteractiveIdleTimeout = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Runs the review command <paramref name="subcommand"/>, or the interactive review if it is empty.
    /// </summary>
    internal async Task<int> ReviewAsync(LocalClient client, ParseResult parsed, string subcommand, CancellationToken cancellationToken)
    {
        List<string> ids = subcommand switch
        {
            "show" => [parsed.GetRequiredValue(CliOptions.ItemId)],
            "approve" or "reject" => [.. parsed.GetRequiredValue(CliOptions.ItemIds)],
            _ => [],
        };
        string? comment = parsed.GetValue(CliOptions.Comment);
        if (subcommand == "" && parsed.GetValue(CliOptions.Json))
        {
            return UsageError("The interactive review does not support --json.");
        }

        string user = parsed.GetValue(CliOptions.User) ?? DefaultUser();
        string? password = ReadPassword(user);
        if (password is null)
        {
            return ExitRejected;
        }

        return subcommand switch
        {
            "" => await ReviewInteractiveAsync(client, user, password, cancellationToken),
            "list" => await ReviewListAsync(client, parsed, user, password, cancellationToken),
            "show" => await ReviewShowAsync(client, parsed, user, password, ids[0], cancellationToken),
            "approve" => await ReviewDecideAsync(client, parsed, ids, id => new ReviewActionRequest(user, password, id, ReviewAction.Approve), cancellationToken),
            _ => await ReviewDecideAsync(client, parsed, ids, id => new ReviewActionRequest(user, password, id, ReviewAction.Reject, Comment: comment), cancellationToken),
        };
    }

    private static string DefaultUser() =>
        Environment.GetEnvironmentVariable(ProtocolConstants.UserEnvironmentVariable) is { Length: > 0 } configured
            ? configured
            : Environment.UserName;

    private string? ReadPassword(string user)
    {
        string? password = _terminal.ReadPassword($"[mailbox review] password for {user}: ");
        if (password is null)
        {
            _error.WriteLine("mailbox: review commands read the password from a terminal, and standard input is not a terminal.");
            return null;
        }

        if (password.Length == 0)
        {
            _error.WriteLine("mailbox: no password was entered.");
            return null;
        }

        return password;
    }

    private async Task<int> ReviewListAsync(LocalClient client, ParseResult parsed, string user, string password, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(new ReviewListRequest(user, password), cancellationToken);
        if (response is not ReviewListResponse list || parsed.GetValue(CliOptions.Json))
        {
            return Print(response, parsed);
        }

        if (list.Entries.Count == 0)
        {
            _out.WriteLine("No pending review items.");
        }

        foreach (ReviewEntry entry in list.Entries)
        {
            string recipients = string.Join(", ", entry.Message.AllRecipients());
            _out.WriteLine($"{entry.ItemId} {StageName(entry.Stage),-8} {Date(entry.CreatedAt)}  {entry.Message.From} -> {recipients}  {entry.Message.Subject}");
        }

        return 0;
    }

    private async Task<int> ReviewShowAsync(LocalClient client, ParseResult parsed, string user, string password, string itemId, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(new ReviewListRequest(user, password), cancellationToken);
        if (response is not ReviewListResponse list)
        {
            return Print(response, parsed);
        }

        ReviewEntry? entry = FindEntry(list, itemId);
        if (entry is null)
        {
            return ExitRejected;
        }

        if (parsed.GetValue(CliOptions.Json))
        {
            _out.WriteLine(JsonSerializer.Serialize(new ReviewListResponse([entry]), ProtocolJsonContext.Default.LocalResponse));
            return 0;
        }

        _out.WriteLine($"Item:     {entry.ItemId}");
        _out.WriteLine($"Review:   {StageName(entry.Stage)} on {entry.Machine}");
        WriteMessage(_out, entry.Message);
        return 0;
    }

    private async Task<int> ReviewDecideAsync(LocalClient client, ParseResult parsed, List<string> ids,
        Func<string, ReviewActionRequest> request, CancellationToken cancellationToken)
    {
        int exitCode = 0;
        foreach (string id in ids)
        {
            LocalResponse response = await client.SendAsync(request(id), cancellationToken);
            if (response is ReviewActionResponse done && !parsed.GetValue(CliOptions.Json))
            {
                _out.WriteLine($"{done.ItemId} {(done.Action == ReviewAction.Approve ? "approved" : "rejected")}");
            }
            else if (Print(response, parsed) != 0)
            {
                exitCode = ExitRejected;
                if (response is ErrorResponse { Code: ErrorCodes.Unauthorized or ErrorCodes.RateLimited or ErrorCodes.HubUnavailable })
                {
                    // The remaining items would fail for the same reason, and each failed login counts toward the lock.
                    break;
                }
            }
        }

        return exitCode;
    }

    private ReviewEntry? FindEntry(ReviewListResponse list, string itemId)
    {
        ReviewEntry? entry = list.Entries.FirstOrDefault(e => e.ItemId == itemId);
        if (entry is null)
        {
            _error.WriteLine($"mailbox: {ErrorCodes.NotFound}: Review item {itemId} is not pending on this machine for this user.");
        }

        return entry;
    }

    private static string StageName(ReviewStage stage) => stage == ReviewStage.Outbound ? "outbound" : "inbound";
}
