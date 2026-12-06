using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Observations;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Planner;

/// <summary>A room whose week the person can plan.</summary>
public sealed record PlannerRoom(Guid Id, string Name, string CentreName);

/// <summary>An activity in a room's plan, with its foundations written out.</summary>
public sealed record PlannedActivityRow(Guid Id, DateOnly Day, string Title, string? Description, LearningFoundation Foundations, string PlannedByName);

/// <summary>One day of a room's week and what is planned for it.</summary>
public sealed record PlannerDay(DateOnly Day, IReadOnlyList<PlannedActivityRow> Activities);

/// <summary>A room's week, Monday to Friday, and the day today at the centre.</summary>
public sealed record PlannerWeek(Guid RoomId, string RoomName, string CentreName, DateOnly Monday, DateOnly Today, IReadOnlyList<PlannerDay> Days);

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
    public static string WeekOf(DateOnly monday) => $"Week of {monday.ToString("dddd, MMMM d", CultureInfo.InvariantCulture)}";

    /// <summary>A day's heading: "Monday, December 7".</summary>
    public static string Day(DateOnly day) => day.ToString("dddd, MMMM d", CultureInfo.InvariantCulture);

    /// <summary>What is wrong with an activity to plan, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(PlannedActivityInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Day is not { } day)
        {
            problems.Add("Choose the day.");
        }
        else if (day < today)
        {
            problems.Add("That day has passed: plan from today on.");
        }
        else if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            problems.Add("Choose a weekday.");
        }
        if (string.IsNullOrWhiteSpace(input.Title))
        {
            problems.Add("Give the activity a name.");
        }
        else if (input.Title.Trim().Length > PlannedActivity.MaxTitleLength)
        {
            problems.Add($"The name can be at most {PlannedActivity.MaxTitleLength} characters.");
        }
        if (input.Description is { } description && description.Trim().Length > PlannedActivity.MaxDescriptionLength)
        {
            problems.Add($"The description can be at most {PlannedActivity.MaxDescriptionLength} characters.");
        }
        var all = LearningFoundation.Belonging | LearningFoundation.WellBeing | LearningFoundation.Engagement | LearningFoundation.Expression;
        if ((input.Foundations & ~all) != 0)
        {
            problems.Add("Choose foundations from the list.");
        }
        return problems;
    }
}

/// <summary>
/// The weekly planner (Milestone 3.2, task 1): the centre's staff (educators, directors and above)
/// plan a room's activities day by day, Monday to Friday, optionally with the foundations of "How
/// does learning happen?" each means to support. Rows go through the tenant-scoped context, so
/// they stay in the organisation and land in the audit log.
/// </summary>
public sealed class PlannerService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string RoomNotFound = "That room wasn't found.";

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
        var days = Enumerable.Range(0, PlannerRules.DaysShown)
            .Select(i => monday.AddDays(i))
            .Select(d => new PlannerDay(d, activities.Where(a => a.Day == d)
                .Select(a => new PlannedActivityRow(a.Id, a.Day, a.Title, a.Description, a.Foundations, a.PlannedByName))
                .ToList()))
            .ToList();
        return new PlannerWeek(room.Id, room.Name, room.CentreName, monday, today, days);
    }

    /// <summary>Plans an activity for a room. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(Guid roomId, PlannedActivityInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var room = await RoomAsync(db, roomId, cancellationToken);
        if (room is null)
        {
            return [RoomNotFound];
        }
        var problems = PlannerRules.Check(input, TodayAt(room.TimeZoneId));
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

    /// <summary>Takes an activity off the plan. False when it isn't found or isn't the person's to change.</summary>
    public async Task<bool> RemoveAsync(Guid activityId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var activity = await db.PlannedActivities.SingleOrDefaultAsync(a => a.Id == activityId, cancellationToken);
        if (activity is null || !ChildrenAccess.CanSee(currentUser.User, activity.CentreId))
        {
            return false;
        }
        db.PlannedActivities.Remove(activity);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private sealed record RoomRow(Guid Id, Guid OrganisationId, Guid CentreId, string Name, string CentreName, string TimeZoneId);

    private async Task<RoomRow?> RoomAsync(AlagaDbContext db, Guid roomId, CancellationToken cancellationToken)
    {
        var room = await db.Rooms.AsNoTracking()
            .Where(r => r.Id == roomId)
            .Select(r => new RoomRow(r.Id, r.OrganisationId, r.CentreId, r.Name, r.Centre.Name, r.Centre.TimeZoneId))
            .SingleOrDefaultAsync(cancellationToken);
        return room is not null && ChildrenAccess.CanSee(currentUser.User, room.CentreId) ? room : null;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= PlannedActivity.MaxNameLength ? name : name[..PlannedActivity.MaxNameLength];
    }
}
