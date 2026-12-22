using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// One entry in a child's daily report (Milestone 1.3, task 1): a meal, a drink, a nap, a diaper
/// change or toilet visit, a mood, an activity, a temperature or health note, a note, or a supply
/// alert. Like attendance events, the device makes the id, so sending twice is safe, and entries
/// are never changed or deleted, which the database enforces: a correction is a new entry that
/// replaces the old one (<see cref="ReplacesEntryId"/>), and <see cref="ReportEntryKind.Removed"/>
/// takes one out. The report as it stands is worked out by <see cref="DailyReport"/>.
/// </summary>
public class ReportEntry : ITenantOwned
{
    /// <summary>Made on the device that recorded the entry.</summary>
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public ReportEntryKind Kind { get; set; }

    /// <summary>The entry this one corrects or takes out: the same child's, which the database enforces.</summary>
    public Guid? ReplacesEntryId { get; set; }

    public MealKind? Meal { get; set; }

    public AmountEaten? Eaten { get; set; }

    /// <summary>The food, drink, activity or note; a health or supply note; or why a sleep check was corrected or taken out.</summary>
    public string? Text { get; set; }

    public int? AmountMl { get; set; }

    /// <summary>For a nap, when the child fell asleep, in UTC.</summary>
    public DateTimeOffset? StartedAtUtc { get; set; }

    /// <summary>For a nap, when the child woke, in UTC, once they have.</summary>
    public DateTimeOffset? EndedAtUtc { get; set; }

    public BathroomResult? Bathroom { get; set; }

    public Mood? Mood { get; set; }

    /// <summary>A temperature taken, in °C, to one decimal place.</summary>
    public decimal? TemperatureC { get; set; }

    public Supply? Supply { get; set; }

    /// <summary>For a sleep check, how the child was lying (Milestone 1.6, task 3).</summary>
    public SleepPosition? Position { get; set; }

    /// <summary>When it was recorded, by the device's clock, in UTC. A late entry keeps its own time.</summary>
    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>When the server stored it.</summary>
    public DateTimeOffset ReceivedAtUtc { get; set; }

    /// <summary>The account signed in when it was recorded. No foreign key: the entry outlives the account.</summary>
    public Guid? RecordedByUserId { get; set; }

    /// <summary>The classroom tablet it was recorded on, if any.</summary>
    public Guid? TabletId { get; set; }

    /// <summary>On a tablet, the staff member who unlocked it with their PIN.</summary>
    public Guid? RecordedByStaffMemberId { get; set; }

    /// <summary>
    /// For an activity put in the report from the weekly planner (Milestone 3.2, task 2), the
    /// planned activity. A correction of it made later doesn't carry it.
    /// </summary>
    public Guid? PlannedActivityId { get; set; }

    public ReportEntryRecord ToRecord(string? recordedBy = null) =>
        new(Id, ChildId, Kind, OccurredAtUtc, ReceivedAtUtc, ReplacesEntryId, Meal, Eaten, Text, AmountMl,
            StartedAtUtc, EndedAtUtc, Bathroom, Mood, TemperatureC, Supply, recordedBy, Position);
}
