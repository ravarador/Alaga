namespace Childcare.Data.Entities;

/// <summary>
/// One row each time the platform starts and its database is brought up to date.
/// Milestone 0.1 uses it to prove the database keeps its data across restarts.
/// </summary>
public class PlatformStart
{
    public int Id { get; set; }

    /// <summary>When the start happened, in UTC.</summary>
    public DateTimeOffset StartedAtUtc { get; set; }

    /// <summary>The build version that started, for example "0.1.0+3f2a9c1".</summary>
    public required string BuildVersion { get; set; }
}
