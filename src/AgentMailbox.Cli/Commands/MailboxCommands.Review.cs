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
    private const string EditSubjectPrefix = "Subject: ";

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
            "show" or "edit" => [parsed.GetRequiredValue(CliOptions.ItemId)],
            "approve" or "reject" => [.. parsed.GetRequiredValue(CliOptions.ItemIds)],
            _ => [],
        };
        bool hasEdit = parsed.GetValue(CliOptions.Subject) is not null || parsed.GetValue(CliOptions.Body) is not null || parsed.GetValue(CliOptions.BodyFile) is not null;
        string? comment = parsed.GetValue(CliOptions.Comment);
        if (subcommand == "" && parsed.GetValue(CliOptions.Json))
        {
            return UsageError("The interactive review does not support --json.");
        }

        if (subcommand == "approve" && ids.Count > 1 && hasEdit)
        {
            return UsageError("approve accepts --subject and --body only for a single item.");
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
            "approve" => await ReviewApproveAsync(client, parsed, user, password, ids, cancellationToken),
            "edit" => await ReviewEditAsync(client, parsed, user, password, ids[0], cancellationToken),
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

    private async Task<int> ReviewApproveAsync(LocalClient client, ParseResult parsed, string user, string password, List<string> ids, CancellationToken cancellationToken)
    {
        string? subject = parsed.GetValue(CliOptions.Subject);
        string? body = null;
        if (parsed.GetValue(CliOptions.Body) is not null || parsed.GetValue(CliOptions.BodyFile) is not null)
        {
            body = await ReadBodyAsync(parsed, cancellationToken);
            if (body is null)
            {
                return ExitUsage;
            }
        }

        return await ReviewDecideAsync(client, parsed, ids,
            id => new ReviewActionRequest(user, password, id, ReviewAction.Approve, subject, body), cancellationToken);
    }

    private async Task<int> ReviewEditAsync(LocalClient client, ParseResult parsed, string user, string password, string itemId, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(new ReviewListRequest(user, password), cancellationToken);
        if (response is not ReviewListResponse list)
        {
            return Print(response, parsed);
        }

        ReviewEntry? entry = FindEntry(list, itemId);
        if (entry is null || await EditInEditorAsync(entry, cancellationToken) is not (string subject, string body))
        {
            return ExitRejected;
        }

        return await ReviewDecideAsync(client, parsed, [itemId],
            id => new ReviewActionRequest(user, password, id, ReviewAction.Approve, subject, body), cancellationToken);
    }

    /// <summary>
    /// Opens the subject and the body of <paramref name="entry"/> in the editor and returns the result.
    /// </summary>
    /// <returns>The edited subject and body, or <see langword="null"/> after reporting why the edit was not accepted.</returns>
    private async Task<(string Subject, string Body)?> EditInEditorAsync(ReviewEntry entry, CancellationToken cancellationToken)
    {
        string original = $"{EditSubjectPrefix}{entry.Message.Subject}\n\n{entry.Message.Body}";
        string path = Path.Combine(Path.GetTempPath(), $"mailbox-review-{entry.ItemId}-{Guid.NewGuid():N}.txt");
        string edited;
        try
        {
            // The file holds the message under review, therefore only the user can read it.
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var writer = new StreamWriter(path, options))
            {
                await writer.WriteAsync(original);
            }

            if (!await _terminal.EditAsync(path, cancellationToken))
            {
                _error.WriteLine("mailbox: the editor failed. The item was not approved.");
                return null;
            }

            edited = await File.ReadAllTextAsync(path, cancellationToken);
        }
        finally
        {
            File.Delete(path);
        }

        if (ParseEdit(edited, entry.Message.Body) is not (string subject, string body))
        {
            _error.WriteLine($"mailbox: the first line must start with '{EditSubjectPrefix}' and the second line must be empty. The item was not approved.");
            return null;
        }

        if (subject == entry.Message.Subject && body == entry.Message.Body)
        {
            _error.WriteLine("mailbox: the message is unchanged. The item was not approved; approve it unchanged instead.");
            return null;
        }

        return (subject, body);
    }

    /// <summary>
    /// Parses the edit file: a subject line, an empty line, then the body.
    /// </summary>
    /// <param name="text">The content of the edit file.</param>
    /// <param name="originalBody">The body before editing. A single line feed appended by the editor to a body without one is removed.</param>
    /// <returns>The subject and the body, or <see langword="null"/> if the file does not have the format.</returns>
    internal static (string Subject, string Body)? ParseEdit(string text, string originalBody)
    {
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        int firstEnd = text.IndexOf('\n', StringComparison.Ordinal);
        string first = firstEnd < 0 ? text : text[..firstEnd];
        if (!first.StartsWith(EditSubjectPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        string body = "";
        if (firstEnd >= 0)
        {
            string rest = text[(firstEnd + 1)..];
            if (rest.Length > 0)
            {
                if (rest[0] != '\n')
                {
                    return null;
                }

                body = rest[1..];
            }
        }

        if (!originalBody.EndsWith('\n') && body.EndsWith('\n'))
        {
            body = body[..^1];
        }

        return (first[EditSubjectPrefix.Length..].Trim(), body);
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
