using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A child's usual week (Milestone 3.4, task 1): the days they come and, each day, the local times
/// they usually arrive and leave, from a given day. A child who comes before school and after it has a
/// second visit that day (Alberta plan, task 19). The staff schedule is checked against it (task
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

    public TimeOnly? MondayReturns { get; set; }

    public TimeOnly? MondayLeavesAgain { get; set; }

    public TimeOnly? TuesdayArrives { get; set; }

    public TimeOnly? TuesdayLeaves { get; set; }

    public TimeOnly? TuesdayReturns { get; set; }

    public TimeOnly? TuesdayLeavesAgain { get; set; }

    public TimeOnly? WednesdayArrives { get; set; }

    public TimeOnly? WednesdayLeaves { get; set; }

    public TimeOnly? WednesdayReturns { get; set; }

    public TimeOnly? WednesdayLeavesAgain { get; set; }

    public TimeOnly? ThursdayArrives { get; set; }

    public TimeOnly? ThursdayLeaves { get; set; }

    public TimeOnly? ThursdayReturns { get; set; }

    public TimeOnly? ThursdayLeavesAgain { get; set; }

    public TimeOnly? FridayArrives { get; set; }

    public TimeOnly? FridayLeaves { get; set; }

    public TimeOnly? FridayReturns { get; set; }

    public TimeOnly? FridayLeavesAgain { get; set; }

    public TimeOnly? SaturdayArrives { get; set; }

    public TimeOnly? SaturdayLeaves { get; set; }

    public TimeOnly? SaturdayReturns { get; set; }

    public TimeOnly? SaturdayLeavesAgain { get; set; }

    public TimeOnly? SundayArrives { get; set; }

    public TimeOnly? SundayLeaves { get; set; }

    public TimeOnly? SundayReturns { get; set; }

    public TimeOnly? SundayLeavesAgain { get; set; }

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

    /// <summary>The usual times of the second visit on a day of the week, after school for example, or null when there is none.</summary>
    public (TimeOnly Returns, TimeOnly LeavesAgain)? SecondVisitOn(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Pair(MondayReturns, MondayLeavesAgain),
        DayOfWeek.Tuesday => Pair(TuesdayReturns, TuesdayLeavesAgain),
        DayOfWeek.Wednesday => Pair(WednesdayReturns, WednesdayLeavesAgain),
        DayOfWeek.Thursday => Pair(ThursdayReturns, ThursdayLeavesAgain),
        DayOfWeek.Friday => Pair(FridayReturns, FridayLeavesAgain),
        DayOfWeek.Saturday => Pair(SaturdayReturns, SaturdayLeavesAgain),
        _ => Pair(SundayReturns, SundayLeavesAgain),
    };

    /// <summary>Sets the times of the second visit on a day of the week; null when there is none.</summary>
    public void SetSecondVisit(DayOfWeek day, (TimeOnly Returns, TimeOnly LeavesAgain)? times)
    {
        var (returns, leavesAgain) = times is { } t ? ((TimeOnly?)t.Returns, (TimeOnly?)t.LeavesAgain) : (null, null);
        switch (day)
        {
            case DayOfWeek.Monday: (MondayReturns, MondayLeavesAgain) = (returns, leavesAgain); break;
            case DayOfWeek.Tuesday: (TuesdayReturns, TuesdayLeavesAgain) = (returns, leavesAgain); break;
            case DayOfWeek.Wednesday: (WednesdayReturns, WednesdayLeavesAgain) = (returns, leavesAgain); break;
            case DayOfWeek.Thursday: (ThursdayReturns, ThursdayLeavesAgain) = (returns, leavesAgain); break;
            case DayOfWeek.Friday: (FridayReturns, FridayLeavesAgain) = (returns, leavesAgain); break;
            case DayOfWeek.Saturday: (SaturdayReturns, SaturdayLeavesAgain) = (returns, leavesAgain); break;
            default: (SundayReturns, SundayLeavesAgain) = (returns, leavesAgain); break;
        }
    }

    private static (TimeOnly, TimeOnly)? Pair(TimeOnly? from, TimeOnly? to) =>
        from is { } f && to is { } t ? (f, t) : null;
}
