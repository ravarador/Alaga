using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>What was practised or tested (Milestone 3.5, task 4).</summary>
public enum SafetyDrillKind
{
    /// <summary>A fire drill: at least once a month (O. Reg. 137/15, s. 68(1)(d), 68(2)).</summary>
    FireDrill,

    /// <summary>A missing child drill: from January 1, 2027 at least once every three months (s. 68.2(3), added by O. Reg. 197/26).</summary>
    MissingChildDrill,

    /// <summary>A test of the fire alarm system, recorded under s. 68(1)(e).</summary>
    FireAlarmTest,

    /// <summary>A test of fire protection equipment, recorded under s. 68(1)(e).</summary>
    FireEquipmentTest,

    /// <summary>Another emergency practised: a lockdown, a shelter in place, an evacuation to the place of shelter.</summary>
    OtherDrill,
}

/// <summary>
/// A drill or test held at a centre (Milestone 3.5, task 4): what, when, how long the evacuation
/// took, how many children and staff took part, and notes. O. Reg. 137/15, s. 68(1)(e) asks for a
/// written record of every fire drill and every test of the fire alarm system and fire protection
/// equipment, kept at least 12 months: Alaga keeps them all. A past event, so the time is UTC.
/// Rows are never changed or deleted: a mistake is corrected by a note on a new record.
/// </summary>
public class SafetyDrill : ITenantOwned
{
    public const int MaxNotesLength = 1000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public SafetyDrillKind Kind { get; set; }

    public DateTimeOffset HeldAtUtc { get; set; }

    /// <summary>How long it took, in seconds, from the alarm to everyone at the place of shelter or accounted for; null when not timed.</summary>
    public int? DurationSeconds { get; set; }

    public int? ChildrenCount { get; set; }

    public int? StaffCount { get; set; }

    public string? Notes { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}
