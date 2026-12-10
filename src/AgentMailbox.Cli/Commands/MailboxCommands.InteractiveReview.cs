using AgentMailbox.Protocol;
using AgentMailbox.Protocol.Local;
using AgentMailbox.Protocol.Review;

namespace AgentMailbox.Cli.Commands;

/// <summary>
/// Implements the interactive review, <c>mailbox review</c> without a subcommand, specified in <c>docs/Review.md</c> section 7.
/// </summary>
/// <remarks>
/// The password is read once and kept only in a local variable of this process. Every request still
/// carries it and is authenticated by the hub, exactly as for the single-line commands. The review
/// ends when the owner quits, when no undecided item remains, or after <see cref="InteractiveIdleTimeout"/>
/// without input, so that an unattended terminal does not keep the password usable.
/// </remarks>
internal sealed partial class MailboxCommands
{
    private const string ChoicePrompt = "[a]pprove, [e]dit and approve, [r]eject, [s]kip, [q]uit? ";

    private async Task<int> ReviewInteractiveAsync(LocalClient client, string user, string password, CancellationToken cancellationToken)
    {
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        int decided = 0;
        while (true)
        {
            // The list is fetched again after each pass, so that items that arrived meanwhile are shown
            // and items decided elsewhere, for example in the console, are not.
            LocalResponse response = await client.SendAsync(new ReviewListRequest(user, password), cancellationToken);
            if (response is not ReviewListResponse list)
            {
                return ReportFailure(response);
            }

            List<ReviewEntry> entries = list.Entries.Where(e => !skipped.Contains(e.ItemId)).ToList();
            if (entries.Count == 0)
            {
                _out.WriteLine(decided == 0 && skipped.Count == 0 ? "No pending review items." : $"Done: {decided} decided, {skipped.Count} skipped.");
                return 0;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                ReviewEntry entry = entries[i];
                _out.WriteLine();
                _out.WriteLine($"=== [{i + 1}/{entries.Count}] {StageName(entry.Stage)} review on {entry.Machine}, item {entry.ItemId}");
                WriteMessage(_out, entry.Message);
                _out.WriteLine();

                ItemResult result = await ReviewOneAsync(client, user, password, entry, cancellationToken);
                switch (result)
                {
                    case ItemResult.Decided:
                        decided++;
                        break;

                    case ItemResult.Skipped:
                        skipped.Add(entry.ItemId);
                        break;

                    case ItemResult.Quit:
                        _out.WriteLine($"Stopped: {decided} decided, {skipped.Count} skipped.");
                        return 0;

                    case ItemResult.Ended:
                        _out.WriteLine($"No input for {InteractiveIdleTimeout.TotalMinutes:0} minutes, or input ended. Stopped: {decided} decided.");
                        return 0;

                    default:
                        return ExitRejected;
                }
            }
        }
    }

    /// <summary>
    /// Asks for and applies the decision on one item.
    /// </summary>
    private async Task<ItemResult> ReviewOneAsync(LocalClient client, string user, string password, ReviewEntry entry, CancellationToken cancellationToken)
    {
        while (true)
        {
            string? choice = await _terminal.ReadLineAsync(ChoicePrompt, InteractiveIdleTimeout, cancellationToken);
            if (choice is null)
            {
                return ItemResult.Ended;
            }

            switch (choice.Trim().ToLowerInvariant())
            {
                case "a" or "approve":
                    return await DecideAsync(client, new ReviewActionRequest(user, password, entry.ItemId, ReviewAction.Approve), cancellationToken);

                case "e" or "edit":
                    if (await EditInEditorAsync(entry, cancellationToken) is (string subject, string body))
                    {
                        return await DecideAsync(client, new ReviewActionRequest(user, password, entry.ItemId, ReviewAction.Approve, subject, body), cancellationToken);
                    }

                    // The edit was not accepted and the reason is reported. The owner chooses again.
                    break;

                case "r" or "reject":
                    string? comment = await _terminal.ReadLineAsync("Comment for the sender (empty for none): ", InteractiveIdleTimeout, cancellationToken);
                    if (comment is null)
                    {
                        return ItemResult.Ended;
                    }

                    return await DecideAsync(client, new ReviewActionRequest(user, password, entry.ItemId, ReviewAction.Reject,
                        Comment: comment.Length == 0 ? null : comment), cancellationToken);

                case "s" or "skip":
                    return ItemResult.Skipped;

                case "q" or "quit":
                    return ItemResult.Quit;

                default:
                    _error.WriteLine("Enter a, e, r, s or q.");
                    break;
            }
        }
    }

    private async Task<ItemResult> DecideAsync(LocalClient client, ReviewActionRequest request, CancellationToken cancellationToken)
    {
        LocalResponse response = await client.SendAsync(request, cancellationToken);
        switch (response)
        {
            case ReviewActionResponse done:
                _out.WriteLine($"{done.ItemId} {(done.Action == ReviewAction.Approve ? "approved" : "rejected")}");
                return ItemResult.Decided;

            case ErrorResponse { Code: ErrorCodes.NotFound or ErrorCodes.AlreadyDecided } gone:
                // Another owner or the console decided the item first. The review continues.
                _error.WriteLine($"mailbox: {gone.Code}: {gone.Detail}");
                return ItemResult.Skipped;

            default:
                ReportFailure(response);
                return ItemResult.Failed;
        }
    }

    private int ReportFailure(LocalResponse response)
    {
        if (response is ErrorResponse error)
        {
            _error.WriteLine($"mailbox: {error.Code}: {error.Detail}");
        }

        return ExitRejected;
    }

    /// <summary>
    /// Specifies the outcome of reviewing one item interactively.
    /// </summary>
    private enum ItemResult
    {
        Decided,
        Skipped,
        Quit,
        Ended,
        Failed,
    }
}
