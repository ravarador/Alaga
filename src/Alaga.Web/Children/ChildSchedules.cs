using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Children;

/// <summary>
/// A day a child usually comes, with the local times they arrive and leave. A child who comes before
/// school and after it has a second visit that day (Alberta plan, task 19).
/// </summary>
public sealed record ScheduleDay(DayOfWeek Day, TimeOnly Arrives, TimeOnly Leaves, TimeOnly? Returns = null, TimeOnly? LeavesAgain = null)
{
    /// <summary>The day's visits in order: one, or two.</summary>
    public IReadOnlyList<(TimeOnly From, TimeOnly Until)> Visits => Returns is { } returns && LeavesAgain is { } again
        ? [(Arrives, Leaves), (returns, again)]
        : [(Arrives, Leaves)];
}

/// <summary>One of a child's usual weeks, as recorded: from which day, and the days they come.</summary>
public sealed record UsualWeekRow(Guid Id, DateOnly StartsOn, IReadOnlyList<ScheduleDay> Days, DateTimeOffset RecordedAtUtc, string RecordedByName)
{
    /// <summary>The usual times on a day of the week, or null when the child doesn't come that day.</summary>
    public ScheduleDay? On(DayOfWeek day) => Days.FirstOrDefault(d => d.Day == day);
}

/// <summary>A day of the week on the form: whether the child comes, and the times, those of a second visit included.</summary>
public sealed record DayInput(bool Comes, TimeOnly? Arrives, TimeOnly? Leaves, TimeOnly? Returns = null, TimeOnly? LeavesAgain = null);

/// <summary>
/// A child's usual week (Milestone 3.4, task 1): the days they come and the local times they
/// arrive and leave, from a given day. The staff schedule is checked against it (task 3). No
/// Ontario rule sets these; they come from the family's enrolment.
/// </summary>
public static class UsualWeekRules
{
    /// <summary>The days of the week, Monday first, as the form and the descriptions list them.</summary>
    public static readonly IReadOnlyList<DayOfWeek> Week =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    public static string Time(TimeOnly time) => Dates.Format(time, "h:mm tt");

    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");

    /// <summary>What is wrong with a usual week to record, or nothing.</summary>
    /// <param name="opensAt">The centre's opening time, if it has one; the times must fall within the opening hours.</param>
    public static IReadOnlyList<string> Check(DateOnly? startsOn, IReadOnlyDictionary<DayOfWeek, DayInput> days, TimeOnly? opensAt, TimeOnly? closesAt)
    {
        ArgumentNullException.ThrowIfNull(days);
        var problems = new List<string>();
        if (startsOn is null)
        {
            problems.Add(Words.Of("Enter the first day this week applies."));
        }
        var coming = Week.Where(d => days.TryGetValue(d, out var input) && input.Comes).ToList();
        if (coming.Count == 0)
        {
            problems.Add(Words.Of("Tick at least one day the child comes."));
        }
        foreach (var day in coming)
        {
            var input = days[day];
            if (input.Arrives is not { } arrives || input.Leaves is not { } leaves)
            {
                problems.Add(Words.Of("Enter the times for {0}.", Dates.DayName(day)));
            }
            else if (arrives >= leaves)
            {
                problems.Add(Words.Of("On {0}, the child must arrive before they leave.", Dates.DayName(day)));
            }
            else if (input.Returns.HasValue != input.LeavesAgain.HasValue)
            {
                problems.Add(Words.Of("On {0}, enter both times of the second visit, or neither.", Dates.DayName(day)));
            }
            else if (leaves >= input.Returns || input.Returns >= input.LeavesAgain)
            {
                problems.Add(Words.Of("On {0}, the second visit must start after the first one ends, and end after it starts.", Dates.DayName(day)));
            }
            else if (opensAt is { } opens && closesAt is { } closes && opens < closes && (arrives < opens || (input.LeavesAgain ?? leaves) > closes))
            {
                problems.Add(Words.Of("On {0}, the times must be within the centre's opening hours, {1} to {2}.", Dates.DayName(day), Time(opens), Time(closes)));
            }
        }
        return problems;
    }

    /// <summary>The days a valid form describes, Monday first.</summary>
    public static IReadOnlyList<ScheduleDay> DaysOf(IReadOnlyDictionary<DayOfWeek, DayInput> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        return Week
            .Where(d => days.TryGetValue(d, out var input) && input.Comes && input.Arrives is not null && input.Leaves is not null)
            .Select(d => new ScheduleDay(d, days[d].Arrives!.Value, days[d].Leaves!.Value, days[d].Returns, days[d].LeavesAgain))
            .ToList();
    }

    /// <summary>The week that applies on a day: the latest starting on or before it, the last recorded first.</summary>
    public static UsualWeekRow? InForce(IEnumerable<UsualWeekRow> weeks, DateOnly day) =>
        weeks.Where(w => w.StartsOn <= day)
            .OrderByDescending(w => w.StartsOn).ThenByDescending(w => w.RecordedAtUtc)
            .FirstOrDefault();

    /// <summary>
    /// The first day, from one on, that the child comes: by their usual week, or on a weekday when it isn't
    /// known, and never while their room is closed.
    /// </summary>
    public static DateOnly NextDay(IReadOnlyCollection<UsualWeekRow> weeks, DateOnly from, CentreCalendar calendar, Guid? roomId)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        // Past the longest closing there can be, and a week more.
        return Enumerable.Range(0, CalendarRules.MaxDays + 7).Select(from.AddDays).FirstOrDefault(
            day => InForce(weeks, day) is { } week
                ? On(week, day, calendar, roomId) is not null
                : day.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !calendar.IsClosed(day, roomId),
            from);
    }

    /// <summary>
    /// The child's times on a date, once the centre's calendar has its say (gaps in the plan, task 7): null
    /// when they don't come that day of the week, or their room is closed.
    /// </summary>
    public static ScheduleDay? On(UsualWeekRow week, DateOnly day, CentreCalendar calendar, Guid? roomId)
    {
        ArgumentNullException.ThrowIfNull(week);
        ArgumentNullException.ThrowIfNull(calendar);
        if (week.On(day.DayOfWeek) is not { } usual)
        {
            return null;
        }
        var visits = calendar.Visits(day, roomId, [.. usual.Visits.Select(v => new DayVisit(v.From, v.Until))]);
        return visits switch
        {
            [] => null,
            [var only] => new ScheduleDay(usual.Day, only.From, only.Until),
            [var first, var second, ..] => new ScheduleDay(usual.Day, first.From, first.Until, second.From, second.Until),
        };
    }

    /// <summary>The next week recorded to start after a day, if any.</summary>
    public static UsualWeekRow? Next(IEnumerable<UsualWeekRow> weeks, DateOnly day) =>
        weeks.Where(w => w.StartsOn > day)
            .OrderBy(w => w.StartsOn).ThenByDescending(w => w.RecordedAtUtc)
            .FirstOrDefault();

    /// <summary>
    /// The week in words, days with the same times together: "Monday to Friday, 8:00 AM to 4:30 PM",
    /// or "Monday, Wednesday and Friday, 8:00 AM to 12:30 PM; Tuesday, 9:00 AM to 3:00 PM". Two visits a
    /// day read "Monday to Friday, 7:15 AM to 8:30 AM and 3:15 PM to 5:30 PM".
    /// </summary>
    public static string Describe(IReadOnlyList<ScheduleDay> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        if (days.Count == 0)
        {
            return Words.Of("No days");
        }
        return string.Join("; ", days
            .GroupBy(d => (d.Arrives, d.Leaves, d.Returns, d.LeavesAgain))
            .OrderBy(g => Position(g.First().Day))
            .Select(g => (On: Days(g.Select(d => d.Day).OrderBy(d => Position(d)).ToList()), Times: g.Key))
            .Select(g => g.Times is { Returns: { } returns, LeavesAgain: { } again }
                ? Words.Of("{0}, {1} to {2} and {3} to {4}", g.On, Time(g.Times.Arrives), Time(g.Times.Leaves), Time(returns), Time(again))
                : Words.Of("{0}, {1} to {2}", g.On, Time(g.Times.Arrives), Time(g.Times.Leaves))));
    }

    /// <summary>Whether the child is expected at a local time, with their times that day: from arriving until leaving, on any of the visits.</summary>
    public static bool ExpectedAt(ScheduleDay? times, TimeOnly at) => times is not null && times.Visits.Any(v => v.From <= at && at < v.Until);

    /// <summary>"Monday to Friday" for three or more days in a row, otherwise "Monday, Wednesday and Friday".</summary>
    private static string Days(IReadOnlyList<DayOfWeek> days)
    {
        var first = Position(days[0]);
        if (days.Count >= 3 && days.Select((d, i) => Position(d) == first + i).All(x => x))
        {
            return Words.Of("{0} to {1}", Dates.DayName(days[0]), Dates.DayName(days[^1]));
        }
        return days.Count == 1 ? Dates.DayName(days[0]) : Words.Of("{0} and {1}", string.Join(", ", days.Take(days.Count - 1).Select(Dates.DayName)), Dates.DayName(days[^1]));
    }

    /// <summary>Where a day falls in the week, Monday first.</summary>
    private static int Position(DayOfWeek day) => ((int)day + 6) % 7;
}

/// <summary>A child's usual weeks, as their page shows them.</summary>
public sealed record ChildUsualWeek(
    Guid ChildId, string ChildName, bool CanManage, string TimeZoneId, DateOnly Today, TimeOnly? OpensAt, TimeOnly? ClosesAt,
    UsualWeekRow? Current, UsualWeekRow? Next, IReadOnlyList<UsualWeekRow> History);

/// <summary>
/// Children's usual weeks (Milestone 3.4, task 1). Everyone who sees a child's record (owners,
/// regional managers, directors and educators, <see cref="ChildrenAccess"/>) sees their week;
/// managers record a new one. Rows go through the tenant-scoped context, so they stay in the
/// organisation and land in the audit log.
/// </summary>
public sealed class ChildScheduleService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string NotFound = "That child wasn't found.";

    public const string NotAllowed = "Only the centre's director or owner can change a child's usual week.";

    /// <summary>A child's usual weeks, or null when the child isn't the person's to see.</summary>
    public async Task<ChildUsualWeek?> ForAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await ChildAsync(db, childId, cancellationToken);
        if (child is null)
        {
            return null;
        }
        var weeks = (await AllAsync(db, [childId], cancellationToken)).GetValueOrDefault(childId) ?? [];
        var today = TodayAt(child.TimeZoneId);
        return new ChildUsualWeek(child.Id, child.Name, ChildrenAccess.CanManage(currentUser.User, child.CentreId), child.TimeZoneId, today,
            child.OpensAt, child.ClosesAt, UsualWeekRules.InForce(weeks, today), UsualWeekRules.Next(weeks, today), weeks);
    }

    /// <summary>Records a usual week. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordAsync(
        Guid childId, DateOnly? startsOn, IReadOnlyDictionary<DayOfWeek, DayInput> days, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await ChildAsync(db, childId, cancellationToken);
        if (child is null)
        {
            return [Words.Of(NotFound)];
        }
        if (!ChildrenAccess.CanManage(currentUser.User, child.CentreId))
        {
            return [Words.Of(NotAllowed)];
        }
        var problems = UsualWeekRules.Check(startsOn, days, child.IsOpen24Hours ? null : child.OpensAt, child.IsOpen24Hours ? null : child.ClosesAt);
        if (problems.Count > 0)
        {
            return problems;
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        var week = new ChildSchedule
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            ChildId = child.Id,
            StartsOn = startsOn!.Value,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = name[..Math.Min(name.Length, ChildSchedule.MaxNameLength)],
        };
        foreach (var day in UsualWeekRules.DaysOf(days))
        {
            week.Set(day.Day, (day.Arrives, day.Leaves));
            week.SetSecondVisit(day.Day, day is { Returns: { } returns, LeavesAgain: { } again } ? (returns, again) : null);
        }
        db.ChildSchedules.Add(week);
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Every usual week of the children given, the last recorded first, by child.</summary>
    internal static async Task<Dictionary<Guid, List<UsualWeekRow>>> AllAsync(AlagaDbContext db, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken)
    {
        var rows = await db.ChildSchedules.AsNoTracking()
            .Where(s => childIds.Contains(s.ChildId))
            .OrderByDescending(s => s.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.ChildId).ToDictionary(g => g.Key, g => g.Select(RowOf).ToList());
    }

    /// <summary>A stored week as a row.</summary>
    public static UsualWeekRow RowOf(ChildSchedule week)
    {
        ArgumentNullException.ThrowIfNull(week);
        var days = UsualWeekRules.Week
            .Select(d => week.On(d) is { } t ? new ScheduleDay(d, t.Arrives, t.Leaves, week.SecondVisitOn(d)?.Returns, week.SecondVisitOn(d)?.LeavesAgain) : null)
            .OfType<ScheduleDay>()
            .ToList();
        return new UsualWeekRow(week.Id, week.StartsOn, days, week.RecordedAtUtc, week.RecordedByName);
    }

    private sealed record ChildRow(
        Guid Id, Guid OrganisationId, Guid CentreId, string Name, string TimeZoneId, TimeOnly? OpensAt, TimeOnly? ClosesAt, bool IsOpen24Hours);

    private async Task<ChildRow?> ChildAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken)
    {
        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == childId)
            .Select(c => new ChildRow(c.Id, c.OrganisationId, c.CentreId,
                (string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName) + " " + c.LastName,
                c.Centre.TimeZoneId, c.Centre.OpensAt, c.Centre.ClosesAt, c.Centre.IsOpen24Hours))
            .SingleOrDefaultAsync(cancellationToken);
        return child is not null && ChildrenAccess.CanSee(currentUser.User, child.CentreId) ? child : null;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        CentreTime.DayAt(time.GetUtcNow(), timeZoneId);
}
