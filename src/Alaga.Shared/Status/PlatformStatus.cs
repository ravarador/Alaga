namespace Alaga.Shared.Status;

/// <summary>The API's answer to GET /api/status. Matches Alaga.Api's PlatformStatusResponse.</summary>
public record PlatformStatus(
    string ApiVersion,
    string Environment,
    DatabaseStatus Database,
    UptimeStatus? Uptime = null);

/// <summary>The website's uptime (Milestone 4.5, task 2), as percents of whole minutes; null before any was measured.</summary>
public record UptimeStatus(
    DateTimeOffset? MeasuredSinceUtc,
    DateTimeOffset? LastBeatUtc,
    double? Last24Hours,
    double? Last30Days);

public record DatabaseStatus(
    bool Connected,
    int StartCount,
    DateTimeOffset? FirstStartedAtUtc,
    DateTimeOffset? LastStartedAtUtc,
    string? Error);
