namespace Alaga.Data.Entities;

/// <summary>
/// Where the demo clock of a development or staging site stands (Milestone 1.2, task 8; build
/// plan, "Demo data and the demo clock"). At most one row, with id <see cref="SingleId"/>; no row
/// means the real time. Kept in the database so the clock stays where it was put when the web
/// app restarts (IIS stops an idle app). Belongs to no organisation: the clock is the whole site's.
/// Production never reads or writes it.
/// </summary>
public class DemoClockSetting
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;

    /// <summary>The real time, in UTC, when the clock was set.</summary>
    public DateTimeOffset SetAtUtc { get; set; }

    /// <summary>The time the demo clock showed at <see cref="SetAtUtc"/>, in UTC. It runs on from there.</summary>
    public DateTimeOffset ShowedUtc { get; set; }

    /// <summary>Who set it, by name, for the demo clock page.</summary>
    public required string SetBy { get; set; }

    /// <summary>How far the demo clock is from the real time.</summary>
    public TimeSpan Offset => ShowedUtc - SetAtUtc;
}
