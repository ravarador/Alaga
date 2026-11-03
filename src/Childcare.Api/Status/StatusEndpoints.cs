using System.Reflection;
using Childcare.Data;
using Microsoft.EntityFrameworkCore;

namespace Childcare.Api.Status;

/// <summary>What the home page shows about the API and its database.</summary>
public record PlatformStatusResponse(
    string ApiVersion,
    string Environment,
    DatabaseStatusResponse Database);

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
        CancellationToken cancellationToken)
    {
        DatabaseStatusResponse database;
        try
        {
            // Resolved here, not as a parameter: without a connection string (the API started on its
            // own instead of through the AppHost) creating the context throws, and the status
            // should say the database isn't connected rather than fail the whole request.
            var db = services.GetRequiredService<ChildcareDbContext>();
            var starts = db.PlatformStarts.AsNoTracking();
            var count = await starts.CountAsync(cancellationToken);
            var first = await starts.OrderBy(s => s.StartedAtUtc).Select(s => (DateTimeOffset?)s.StartedAtUtc).FirstOrDefaultAsync(cancellationToken);
            var last = await starts.OrderByDescending(s => s.StartedAtUtc).Select(s => (DateTimeOffset?)s.StartedAtUtc).FirstOrDefaultAsync(cancellationToken);
            database = new DatabaseStatusResponse(true, count, first, last, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            loggerFactory.CreateLogger(typeof(StatusEndpoints)).LogWarning(ex, "Database status check failed");
            database = new DatabaseStatusResponse(false, 0, null, null, "The database could not be reached.");
        }

        return new PlatformStatusResponse(ApiVersion, environment.EnvironmentName, database);
    }
}
