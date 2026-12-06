using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A child's usual week (Milestone 3.4, task 1): the days they come and, each day, the local times
/// they usually arrive and leave, from a given day. The staff schedule is checked against it (task
/// 3). Times are local to the centre's time zone, as they are future times. Rows are never changed
/// or deleted: a new week is a new row, and the latest one starting on or before a day applies.
/// </summary>
public class ChildSchedule : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>The first day this week applies, local to the centre.</summary>
    public DateOnly StartsOn { get; set; }

    public TimeOnly? MondayArrives { get; set; }

    public TimeOnly? MondayLeaves { get; set; }

    public TimeOnly? TuesdayArrives { get; set; }

    public TimeOnly? TuesdayLeaves { get; set; }

    public TimeOnly? WednesdayArrives { get; set; }

    public TimeOnly? WednesdayLeaves { get; set; }

    public TimeOnly? ThursdayArrives { get; set; }

    public TimeOnly? ThursdayLeaves { get; set; }

    public TimeOnly? FridayArrives { get; set; }

    public TimeOnly? FridayLeaves { get; set; }

    public TimeOnly? SaturdayArrives { get; set; }

    public TimeOnly? SaturdayLeaves { get; set; }

    public TimeOnly? SundayArrives { get; set; }

    public TimeOnly? SundayLeaves { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    /// <summary>The usual times on a day of the week, or null when the child doesn't come that day.</summary>
    public (TimeOnly Arrives, TimeOnly Leaves)? On(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Pair(MondayArrives, MondayLeaves),
        DayOfWeek.Tuesday => Pair(TuesdayArrives, TuesdayLeaves),
        DayOfWeek.Wednesday => Pair(WednesdayArrives, WednesdayLeaves),
        DayOfWeek.Thursday => Pair(ThursdayArrives, ThursdayLeaves),
        DayOfWeek.Friday => Pair(FridayArrives, FridayLeaves),
        DayOfWeek.Saturday => Pair(SaturdayArrives, SaturdayLeaves),
        _ => Pair(SundayArrives, SundayLeaves),
    };

    /// <summary>Sets the usual times on a day of the week; null when the child doesn't come that day.</summary>
    public void Set(DayOfWeek day, (TimeOnly Arrives, TimeOnly Leaves)? times)
    {
        var (arrives, leaves) = times is { } t ? ((TimeOnly?)t.Arrives, (TimeOnly?)t.Leaves) : (null, null);
        switch (day)
        {
            case DayOfWeek.Monday: (MondayArrives, MondayLeaves) = (arrives, leaves); break;
            case DayOfWeek.Tuesday: (TuesdayArrives, TuesdayLeaves) = (arrives, leaves); break;
            case DayOfWeek.Wednesday: (WednesdayArrives, WednesdayLeaves) = (arrives, leaves); break;
            case DayOfWeek.Thursday: (ThursdayArrives, ThursdayLeaves) = (arrives, leaves); break;
            case DayOfWeek.Friday: (FridayArrives, FridayLeaves) = (arrives, leaves); break;
            case DayOfWeek.Saturday: (SaturdayArrives, SaturdayLeaves) = (arrives, leaves); break;
            default: (SundayArrives, SundayLeaves) = (arrives, leaves); break;
        }
    }

    private static (TimeOnly, TimeOnly)? Pair(TimeOnly? arrives, TimeOnly? leaves) =>
        arrives is { } a && leaves is { } l ? (a, l) : null;
}
