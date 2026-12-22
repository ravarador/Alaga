using System.Reflection;
using Alaga.Data;
using Alaga.Data.Platform;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Api.Status;

/// <summary>What the home page shows about the API and its database.</summary>
/// <param name="OldTimeZones">
/// The time zones Canadian centres use that this server's own time data has wrong or doesn't have
/// (<see cref="CentreTime.OldOnThisMachine"/>): empty on a server with the 2026 clock changes.
/// </param>
public record PlatformStatusResponse(
    string ApiVersion,
    string Environment,
    DatabaseStatusResponse Database,
    UptimeResponse? Uptime = null,
    IReadOnlyList<string>? OldTimeZones = null);

/// <summary>The website's uptime (Milestone 4.5, task 2): percents of whole minutes, null before any was measured.</summary>
public record UptimeResponse(
    DateTimeOffset? MeasuredSinceUtc,
    DateTimeOffset? LastBeatUtc,
    double? Last24Hours,
    double? Last30Days);

public record DatabaseStatusResponse(
    bool Connected,
    int StartCount,
    DateTimeOffset? FirstStartedAtUtc,
    DateTimeOffset? LastStartedAtUtc,
    string? Error);

public static class StatusEndpoints
{
    public static readonly string ApiVersion = typeof(StatusEndpoints).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    public static IEndpointRouteBuilder MapStatusEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/status", GetStatusAsync)
            .WithName("GetStatus")
            .WithSummary("Build version and database status, shown on the home page.");

        return endpoints;
    }

    internal static async Task<PlatformStatusResponse> GetStatusAsync(
        IServiceProvider services,
        IHostEnvironment environment,
        ILoggerFactory loggerFactory,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        DatabaseStatusResponse database;
        UptimeResponse? uptime = null;
        try
        {
            // Resolved here, not as a parameter: without a connection string (the API started on its
            // own instead of through the AppHost) creating the context throws, and the status
            // should say the database isn't connected rather than fail the whole request.
            var db = services.GetRequiredService<AlagaDbContext>();
            var starts = db.PlatformStarts.AsNoTracking();
            var count = await starts.CountAsync(cancellationToken);
            var first = await starts.OrderBy(s => s.StartedAtUtc).Select(s => (DateTimeOffset?)s.StartedAtUtc).FirstOrDefaultAsync(cancellationToken);
            var last = await starts.OrderByDescending(s => s.StartedAtUtc).Select(s => (DateTimeOffset?)s.StartedAtUtc).FirstOrDefaultAsync(cancellationToken);
            database = new DatabaseStatusResponse(true, count, first, last, null);
            var summary = await UptimeRules.ReadAsync(db, time.GetUtcNow(), cancellationToken);
            uptime = new UptimeResponse(summary.MeasuredSinceUtc, summary.LastBeatUtc, summary.Last24Hours, summary.Last30Days);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggerFactory.CreateLogger(typeof(StatusEndpoints)).LogWarning(ex, "Database status check failed");
            database = new DatabaseStatusResponse(false, 0, null, null, "The database could not be reached.");
        }

        return new PlatformStatusResponse(ApiVersion, environment.EnvironmentName, database, uptime, CentreTime.OldOnThisMachine);
    }
}
