namespace Alaga.Shared.Status;

/// <summary>The API's answer to GET /api/status. Matches Alaga.Api's PlatformStatusResponse.</summary>
public record PlatformStatus(
    string ApiVersion,
    string Environment,
    DatabaseStatus Database);

public record DatabaseStatus(
    bool Connected,
    int StartCount,
    DateTimeOffset? FirstStartedAtUtc,
    DateTimeOffset? LastStartedAtUtc,
    string? Error);
