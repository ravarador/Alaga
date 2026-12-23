using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Observations;
using Alaga.Web.Attendance;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Alaga.Ratios;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Planner;

/// <summary>A room whose week the person can plan.</summary>
public sealed record PlannerRoom(Guid Id, string Name, string CentreName);

/// <summary>
/// An activity in a room's plan. Once done (task 2), <paramref name="DoneFor"/> names the children
/// it was put in the reports of, in name order.
/// </summary>
public sealed record PlannedActivityRow(
    Guid Id, DateOnly Day, string Title, string? Description, LearningFoundation Foundations, string PlannedByName,
    DateTimeOffset? DoneAtUtc = null, string? DoneByName = null, IReadOnlyList<string>? DoneFor = null)
{
    public bool IsDone => DoneAtUtc is not null;
}

/// <summary>A child who can be marked as taking part in an activity: in the room and checked in today.</summary>
public sealed record TakingPartChild(Guid Id, string Name);

/// <summary>One day of a room's week and what is planned for it.</summary>
public sealed record PlannerDay(DateOnly Day, IReadOnlyList<PlannedActivityRow> Activities);

/// <summary>A room's week, Monday to Friday, the centre's province and the day today there.</summary>
public sealed record PlannerWeek(
    Guid RoomId, string RoomName, string CentreName, string Province, DateOnly Monday, DateOnly Today, IReadOnlyList<PlannerDay> Days, CentreCalendar Calendar);

/// <summary>An activity to plan.</summary>
public sealed record PlannedActivityInput(DateOnly? Day, string? Title, string? Description, LearningFoundation Foundations);

/// <summary>The rules for the weekly planner (Milestone 3.2, task 1).</summary>
public static class PlannerRules
{
    /// <summary>The days a week shows: Monday to Friday. Alaga's choice; centres open at weekends are a known gap.</summary>
    public const int DaysShown = 5;

    /// <summary>The Monday of the week <paramref name="day"/> is in.</summary>
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>A week's heading: "Week of Monday, December 7".</summary>
    public static string WeekOf(DateOnly monday) => Words.Of("Week of {0}", Dates.Format(monday, "dddd, MMMM d"));

    /// <summary>A day's heading: "Monday, December 7".</summary>
    public static string Day(DateOnly day) => Alaga.Ratios.Localization.Dates.Format(day, "dddd, MMMM d");

    /// <summary>What is wrong with an activity to plan, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(PlannedActivityInput input, DateOnly today, string province)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Day is not { } day)
        {
            problems.Add(Words.Of("Choose the day."));
        }
        else if (day < today)
        {
            problems.Add(Words.Of("That day has passed: plan from today on."));
        }
        else if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            problems.Add(Words.Of("Choose a weekday."));
        }
        if (string.IsNullOrWhiteSpace(input.Title))
        {
            problems.Add(Words.Of("Give the activity a name."));
        }
        else if (input.Title.Trim().Length > PlannedActivity.MaxTitleLength)
        {
            problems.Add(Words.Of("The name can be at most {0} characters.", PlannedActivity.MaxTitleLength));
        }
        if (input.Description is { } description && description.Trim().Length > PlannedActivity.MaxDescriptionLength)
        {
            problems.Add(Words.Of("The description can be at most {0} characters.", PlannedActivity.MaxDescriptionLength));
        }
        if (!ObservationRules.AreFrom(input.Foundations, province))
        {
            problems.Add(ObservationRules.NeedsOne(province) ? Words.Of("Choose foundations from the list.") : Words.Of("Choose goals from the list."));
        }
        return problems;
    }
}

/// <summary>
/// The weekly planner (Milestone 3.2, task 1): the centre's staff (educators, directors and above)
/// plan a room's activities day by day, Monday to Friday, optionally with the foundations or goals
/// of the province's learning framework each means to support. On its day, an activity is marked done (task 2):
/// an activity entry goes into the daily report of each child who took part, one entry per child,
/// so each can be changed on its own like any other entry. Rows go through the tenant-scoped
/// context, so they stay in the organisation and land in the audit log.
/// </summary>
public sealed class PlannerService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null)
{
    public const string RoomNotFound = "That room wasn't found.";

    public const string ActivityNotFound = "That activity wasn't found.";

    public const string AlreadyDone = "It was already marked done.";

    /// <summary>The rooms the person can plan, by centre and name.</summary>
    public async Task<IReadOnlyList<PlannerRoom>> RoomsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rooms = await db.Rooms.AsNoTracking()
            .Select(r => new { r.Id, r.Name, r.CentreId, CentreName = r.Centre.Name })
            .ToListAsync(cancellationToken);
        return rooms.Where(r => ChildrenAccess.CanSee(currentUser.User, r.CentreId))
            .OrderBy(r => r.CentreName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new PlannerRoom(r.Id, r.Name, r.CentreName))
            .ToList();
    }

    /// <summary>
    /// A room's week, the one <paramref name="day"/> is in (next week when null, as the planner is
    /// for planning ahead), or null when the room isn't the person's to see.
    /// </summary>
    public async Task<PlannerWeek?> WeekAsync(Guid roomId, DateOnly? day, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var room = await RoomAsync(db, roomId, cancellationToken);
        if (room is null)
        {
            return null;
        }
        var today = TodayAt(room.TimeZoneId);
        var monday = PlannerRules.MondayOf(day ?? today.AddDays(7));
        var friday = monday.AddDays(PlannerRules.DaysShown - 1);
        var activities = await db.PlannedActivities.AsNoTracking()
            .Where(a => a.RoomId == roomId && a.Day >= monday && a.Day <= friday)
            .OrderBy(a => a.Day).ThenBy(a => a.PlannedAtUtc)
            .ToListAsync(cancellationToken);
        var doneIds = activities.Where(a => a.DoneAtUtc is not null).Select(a => a.Id).ToList();
        var doneFor = Enumerable.Empty<(Guid Activity, string Name)>().ToLookup(x => x.Activity, x => x.Name);
        if (doneIds.Count > 0)
        {
            doneFor = (await db.ReportEntries.AsNoTracking()
                .Where(e => e.PlannedActivityId != null && doneIds.Contains(e.PlannedActivityId.Value))
                .Join(db.Children, e => e.ChildId, c => c.Id, (e, c) => new { Activity = e.PlannedActivityId!.Value, Name = c.FirstName + " " + c.LastName })
                .ToListAsync(cancellationToken))
                .ToLookup(x => x.Activity, x => x.Name);
        }
        var days = Enumerable.Range(0, PlannerRules.DaysShown)
            .Select(i => monday.AddDays(i))
            .Select(d => new PlannerDay(d, activities.Where(a => a.Day == d)
                .Select(a => new PlannedActivityRow(a.Id, a.Day, a.Title, a.Description, a.Foundations, a.PlannedByName,
                    a.DoneAtUtc, a.DoneByName,
                    a.DoneAtUtc is null ? null : doneFor[a.Id].Order(StringComparer.CurrentCultureIgnoreCase).ToList()))
                .ToList()))
            .ToList();
        return new PlannerWeek(
            room.Id, room.Name, room.CentreName, room.Province, monday, today, days, await CalendarService.OfAsync(db, room.CentreId, monday, friday, cancellationToken));
    }

    /// <summary>Plans an activity for a room. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(Guid roomId, PlannedActivityInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var room = await RoomAsync(db, roomId, cancellationToken);
        if (room is null)
        {
            return [Words.Of(RoomNotFound)];
        }
        var problems = PlannerRules.Check(input, TodayAt(room.TimeZoneId), room.Province);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.PlannedActivities.Add(new PlannedActivity
        {
            Id = Guid.NewGuid(),
            OrganisationId = room.OrganisationId,
            CentreId = room.CentreId,
            RoomId = room.Id,
            Day = input.Day!.Value,
            Title = input.Title!.Trim(),
            Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim(),
            Foundations = input.Foundations,
            PlannedAtUtc = time.GetUtcNow(),
            PlannedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes an activity off the plan. False when it isn't found, isn't the person's to change, or is done (task 2).</summary>
    public async Task<bool> RemoveAsync(Guid activityId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var activity = await db.PlannedActivities.SingleOrDefaultAsync(a => a.Id == activityId, cancellationToken);
        if (activity is null || !ChildrenAccess.CanSee(currentUser.User, activity.CentreId))
        {
            return false;
        }
        if (activity.DoneAtUtc is not null)
        {
            // Done: its entries in the children's reports point at it, so it stays on the plan.
            return false;
        }
        db.PlannedActivities.Remove(activity);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// The children who can be marked as taking part in an activity: those in its room who are
    /// checked in today at the centre, so their report is open, in name order. Empty unless the
    /// activity is today's and not done yet.
    /// </summary>
    public async Task<IReadOnlyList<TakingPartChild>> TakingPartAsync(Guid activityId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var activity = await ActivityAsync(db, activityId, cancellationToken);
        if (activity is null || activity.DoneAtUtc is not null || activity.Day != TodayAt(activity.TimeZoneId))
        {
            return [];
        }
        var checkedIn = await CheckedInTodayAsync(db, activity, cancellationToken);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.RoomId == activity.RoomId && checkedIn.Contains(c.Id))
            .Select(c => new { c.Id, Name = c.FirstName + " " + c.LastName })
            .ToListAsync(cancellationToken);
        return children
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new TakingPartChild(c.Id, c.Name))
            .ToList();
    }

    /// <summary>
    /// Marks an activity done on its day and puts it in the daily report of each child who took
    /// part: an activity entry with its name, one per child, recorded now by the person. The
    /// children must be at the centre and checked in today; they are usually the room's, and a
    /// visitor from another room can be passed too. Nothing when saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> MarkDoneAsync(Guid activityId, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(childIds);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var row = await ActivityAsync(db, activityId, cancellationToken);
        if (row is null)
        {
            return [Words.Of(ActivityNotFound)];
        }
        if (row.DoneAtUtc is not null)
        {
            return [Words.Of(AlreadyDone)];
        }
        var today = TodayAt(row.TimeZoneId);
        if (row.Day != today)
        {
            return [row.Day > today
                ? Words.Of("It is planned for {0}: mark it done on that day.", PlannerRules.Day(row.Day))
                : Words.Of("Its day has passed: an activity is marked done on its day, while the children's reports are open.")];
        }
        var ids = childIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return [Words.Of("Choose the children who took part.")];
        }
        var atCentre = await db.Children.AsNoTracking()
            .Where(c => ids.Contains(c.Id) && c.CentreId == row.CentreId)
            .Select(c => new { c.Id, Name = string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName })
            .ToListAsync(cancellationToken);
        if (atCentre.Count != ids.Count)
        {
            return [Words.Of("A child who took part isn't at this centre.")];
        }
        var checkedIn = await CheckedInTodayAsync(db, row, cancellationToken);
        var notIn = atCentre.Where(c => !checkedIn.Contains(c.Id)).Select(c => c.Name).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (notIn.Count > 0)
        {
            return [notIn.Count == 1
                ? Words.Of("{0} isn't checked in today, so their report isn't open.", notIn[0])
                : Words.Of("{0} aren't checked in today, so their report isn't open.", string.Join(", ", notIn))];
        }

        // Checked again on the row that is saved: its DoneAtUtc as read here is what the save
        // requires to be unchanged, so a mark made since by someone else stops this one.
        var activity = await db.PlannedActivities.SingleAsync(a => a.Id == activityId, cancellationToken);
        if (activity.DoneAtUtc is not null)
        {
            return [Words.Of(AlreadyDone)];
        }
        var now = time.GetUtcNow();
        var name = NameOf();
        activity.DoneAtUtc = now;
        activity.DoneByName = name;
        foreach (var childId in ids)
        {
            db.ReportEntries.Add(new ReportEntry
            {
                Id = Guid.NewGuid(),
                OrganisationId = activity.OrganisationId,
                CentreId = activity.CentreId,
                ChildId = childId,
                Kind = ReportEntryKind.Activity,
                // The activity's name fits: names are at most 200 characters, report text 500.
                Text = activity.Title,
                OccurredAtUtc = now,
                ReceivedAtUtc = now,
                RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
                PlannedActivityId = activity.Id,
            });
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Someone else marked it done since it was read: their entries stand, and none are added.
            return [Words.Of(AlreadyDone)];
        }
        changes?.Publish(activity.CentreId);
        return [];
    }

    private sealed record ActivityRow(Guid Id, Guid CentreId, Guid RoomId, DateOnly Day, DateTimeOffset? DoneAtUtc, string TimeZoneId);

    private async Task<ActivityRow?> ActivityAsync(AlagaDbContext db, Guid activityId, CancellationToken cancellationToken)
    {
        var activity = await db.PlannedActivities.AsNoTracking()
            .Where(a => a.Id == activityId)
            .Join(db.Centres, a => a.CentreId, c => c.Id, (a, c) => new ActivityRow(a.Id, a.CentreId, a.RoomId, a.Day, a.DoneAtUtc, c.TimeZoneId))
            .SingleOrDefaultAsync(cancellationToken);
        return activity is not null && ChildrenAccess.CanSee(currentUser.User, activity.CentreId) ? activity : null;
    }

    private static Task<HashSet<Guid>> CheckedInTodayAsync(AlagaDbContext db, ActivityRow activity, CancellationToken cancellationToken)
    {
        var (from, until) = AttendanceService.DayInUtc(activity.Day, CentreTime.Zone(activity.TimeZoneId));
        return ReportService.CheckedInAsync(db, activity.CentreId, from, until, childId: null, cancellationToken);
    }

    private sealed record RoomRow(Guid Id, Guid OrganisationId, Guid CentreId, string Name, string CentreName, string TimeZoneId, string Province);

    private async Task<RoomRow?> RoomAsync(AlagaDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new RoomRow(r.Id, r.OrganisationId, r.CentreId, r.Name, r.Centre.Name, r.Centre.TimeZoneId, r.Centre.Province))
            .SingleOrDefaultAsync(cancellationToken);
        return room is not null && ChildrenAccess.CanSee(currentUser.User, room.CentreId) ? room : null;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= PlannedActivity.MaxNameLength ? name : name[..PlannedActivity.MaxNameLength];
    }
}
