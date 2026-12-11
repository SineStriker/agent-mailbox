using System.Globalization;
using System.Text.RegularExpressions;

using AgentMailbox.Hub.Accounts;
using AgentMailbox.Hub.Storage;
using AgentMailbox.Protocol;

namespace AgentMailbox.Hub.ConsoleApi;

/// <summary>
/// Maps the data retention and cleanup API, see <c>docs/Review.md</c> section 8.4.
/// </summary>
internal static partial class ConsoleEndpoints
{
    private static void MapDataApi(RouteGroupBuilder admin)
    {
        RouteGroupBuilder data = admin.MapGroup("/data");
        data.AddEndpointFilter(RequireRootAsync);
        data.MapGet("", GetData);
        data.MapGet("/cleanup", PreviewCleanup);
        data.MapPost("/cleanup", CleanupAsync);
        data.MapPut("/retention", PutRetentionAsync);
        data.MapPost("/vacuum", VacuumAsync);
    }

    private static IResult GetData(HubStore store) => Results.Json(store.Summarize(), ConsoleJsonContext.Default.DataSummary);

    private static IResult PreviewCleanup(HubStore store, TimeProvider time, string? before) =>
        ParseCutoff(before, time) is { } cutoff
            ? Results.Json(store.CountRemovable(cutoff), ConsoleJsonContext.Default.CleanupCounts)
            : InvalidCutoff();

    private static async Task<IResult> CleanupAsync(HttpContext http, HubStore store, TimeProvider time, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (CleanupRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.CleanupRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (ParseCutoff(request.Before, time) is not { } cutoff)
        {
            return InvalidCutoff();
        }

        CleanupCounts removed = store.RemoveBefore(cutoff, request.Messages, request.Audit);
        Log(http, loggers, "{Admin} removed {Messages} message(s), {Audit} audit record(s) and {Writes} write(s) before {Before}",
            User(http), removed.Messages, removed.AuditRecords, removed.FileWrites, cutoff.ToString("O", CultureInfo.InvariantCulture));
        return Results.Json(removed, ConsoleJsonContext.Default.CleanupCounts);
    }

    private static async Task<IResult> PutRetentionAsync(HttpContext http, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
    {
        (RetentionRequest? request, IResult? invalid) = await ReadAsync(http, ConsoleJsonContext.Default.RetentionRequest);
        if (request is null)
        {
            return invalid!;
        }

        if (Confirm(http, authenticator, request.Password) is { } denied)
        {
            return denied;
        }

        if (request.MessageRetentionDays is < HubStore.MinRetentionDays or > HubStore.MaxRetentionDays
            || request.AuditRetentionDays is < HubStore.MinRetentionDays or > HubStore.MaxRetentionDays)
        {
            return Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest,
                $"A retention must be null or between {HubStore.MinRetentionDays} and {HubStore.MaxRetentionDays} days.");
        }

        store.SetRetention(request.MessageRetentionDays, request.AuditRetentionDays);
        Log(http, loggers, "{Admin} set the retention to {Messages} day(s) for messages and {Audit} day(s) for operation records",
            User(http), request.MessageRetentionDays?.ToString(CultureInfo.InvariantCulture) ?? "unlimited",
            request.AuditRetentionDays?.ToString(CultureInfo.InvariantCulture) ?? "unlimited");
        return Results.Json(store.Summarize(), ConsoleJsonContext.Default.DataSummary);
    }

    private static async Task<IResult> VacuumAsync(HttpContext http, HubStore store, PasswordAuthenticator authenticator, ILoggerFactory loggers)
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

        long bytes = store.Summarize().DatabaseBytes;
        store.Vacuum();
        DataSummary summary = store.Summarize();
        Log(http, loggers, "{Admin} compacted the database from {Before} to {After} bytes", User(http), bytes, summary.DatabaseBytes);
        return Results.Json(summary, ConsoleJsonContext.Default.DataSummary);
    }

    /// <summary>
    /// Returns the cutoff time of <paramref name="text"/>, or <see langword="null"/> if it lacks an explicit UTC offset or lies in the future.
    /// </summary>
    private static DateTimeOffset? ParseCutoff(string? text, TimeProvider time) =>
        text is not null && ExplicitOffset().IsMatch(text)
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset cutoff)
            && cutoff <= time.GetUtcNow()
            ? cutoff
            : null;

    private static IResult InvalidCutoff() =>
        Error(StatusCodes.Status400BadRequest, ErrorCodes.InvalidRequest, "before must be a time with a UTC offset, such as 2026-01-01T00:00:00Z, and not in the future.");

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:\d{2})$")]
    private static partial Regex ExplicitOffset();
}
