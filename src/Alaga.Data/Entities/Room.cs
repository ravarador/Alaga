using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A room in a centre. It serves one age group, whose ratio and maximum group size come from the
/// centre's province's rule pack. The database refuses a centre that belongs to another organisation.
/// </summary>
public class Room : ITenantOwned
{
    public Guid Id { get; set; }

    /// <summary>The organisation (tenant) the room belongs to, kept on the row for tenant isolation.</summary>
    public Guid OrganisationId { get; set; }

    public Organisation Organisation { get; set; } = null!;

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    public required string Name { get; set; }

    public AgeGroup AgeGroup { get; set; }

    /// <summary>The number of children the room is licensed for.</summary>
    public int LicensedCapacity { get; set; }

    /// <summary>
    /// When the room's rest period starts each day, local time in the centre's time zone, if it
    /// has one. Only toddler and preschool rooms may have one (<see cref="Rules.OpeningHours"/>).
    /// </summary>
    public TimeOnly? RestPeriodStartsAt { get; set; }

    /// <summary>How long the rest period lasts, at most 2 hours.</summary>
    public int? RestPeriodMinutes { get; set; }

    /// <summary>
    /// How often staff check each sleeping child in this room, in minutes, from the centre's sleep
    /// supervision policy (Milestone 1.6, task 3); null when the room has no timed checks.
    /// </summary>
    public int? SleepCheckMinutes { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}
