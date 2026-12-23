using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Menus;

/// <summary>A centre whose menu the signed-in person enters, with today's date there.</summary>
public sealed record MenuCentre(Guid Id, string Name, DateOnly Today);

/// <summary>A centre's menu for one week, Monday to Sunday: a cell for every day and meal.</summary>
/// <param name="Calendar">The week's closed days and events (gaps in the plan, task 7), with the centre's <paramref name="Rooms"/> to name.</param>
public sealed record MenuWeek(
    Guid CentreId, DateOnly Monday, IReadOnlyList<MenuCell> Cells, CentreCalendar Calendar, IReadOnlyList<(Guid Id, string Name)> Rooms)
{
    public string? Food(DateOnly date, MealKind meal) => Cells.FirstOrDefault(c => c.Date == date && c.Meal == meal)?.Food;
}

/// <summary>
/// Reads and saves centres' menus (Milestone 1.3, task 3), for the people who set up the centre's
/// rooms (<see cref="SetupAccess.CanManageMenus"/>), checked here and not only hidden on screen.
/// Changes go through the tenant-scoped context, so they stay in the organisation and land in the
/// audit log. Saving tells the centre's classroom tablets, so today's menu reaches them at once.
/// </summary>
public sealed class MenuService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null)
{
    public const string NotAllowed = "You can't change the menu at this centre.";

    public async Task<IReadOnlyList<MenuCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken);
        var now = time.GetUtcNow();
        return centres
            .Where(c => SetupAccess.CanManageMenus(currentUser.User, c.Id))
            .Select(c => new MenuCentre(
                c.Id, c.Name,
                CentreTime.DayAt(now, c.TimeZoneId)))
            .ToList();
    }

    public async Task<MenuWeek> WeekAsync(Guid centreId, DateOnly monday, CancellationToken cancellationToken = default)
    {
        Check(centreId, monday);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var sunday = monday.AddDays(6);
        var items = await db.MenuItems.AsNoTracking()
            .Where(m => m.CentreId == centreId && m.Date >= monday && m.Date <= sunday)
            .ToListAsync(cancellationToken);
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).OrderBy(r => r.Name).Select(r => new { r.Id, r.Name }).ToListAsync(cancellationToken);
        return new MenuWeek(
            centreId, monday,
            items.OrderBy(m => m.Date).ThenBy(m => m.Meal).Select(m => new MenuCell(m.Date, m.Meal, m.Food)).ToList(),
            await CalendarService.OfAsync(db, centreId, monday, sunday, cancellationToken), rooms.Select(r => (r.Id, r.Name)).ToList());
    }

    /// <summary>
    /// What a centre puts up (gaps in the plan, task 10): the menu of a week and of the one after. Null when
    /// the menu isn't the person's to enter, or the day isn't a Monday.
    /// </summary>
    public async Task<MenuToPutUp?> ToPutUpAsync(Guid centreId, DateOnly monday, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId) || monday.DayOfWeek != DayOfWeek.Monday)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => new { c.Name, c.TimeZoneId }).SingleOrDefaultAsync(cancellationToken);
        return centre is null
            ? null
            : new MenuToPutUp(centre.Name, centre.TimeZoneId, [await WeekAsync(centreId, monday, cancellationToken), await WeekAsync(centreId, monday.AddDays(7), cancellationToken)]);
    }

    /// <summary>
    /// Saves the cells given and leaves the week's other meals as they are: a food is added or
    /// changed, and an empty one takes the meal off the menu. Returns what is wrong, or null.
    /// </summary>
    public async Task<string?> SaveWeekAsync(Guid centreId, DateOnly monday, IReadOnlyList<MenuCell> cells, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cells);
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId))
        {
            return Words.Of(NotAllowed);
        }
        if (monday.DayOfWeek != DayOfWeek.Monday)
        {
            return Words.Of("A menu week starts on a Monday.");
        }
        var sunday = monday.AddDays(6);
        var cleaned = new Dictionary<(DateOnly, MealKind), string?>();
        foreach (var cell in cells)
        {
            if (cell.Date < monday || cell.Date > sunday)
            {
                return Words.Of("{0} isn't in the week of {1}.", cell.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), MenuFile.Week(monday));
            }
            var food = string.IsNullOrWhiteSpace(cell.Food) ? null : cell.Food.Trim();
            if (food is { Length: > MenuItem.MaxFoodLength })
            {
                return Words.Of("The {0} on {1} is longer than {2} characters.", Alaga.Shared.Reports.ReportWords.Meal(cell.Meal).ToLowerInvariant(), Dates.DayName(cell.Date.DayOfWeek), MenuItem.MaxFoodLength);
            }
            cleaned[(cell.Date, cell.Meal)] = food;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Words.Of(NotAllowed);
        }
        var stored = (await db.MenuItems
                .Where(m => m.CentreId == centreId && m.Date >= monday && m.Date <= sunday)
                .ToListAsync(cancellationToken))
            .ToDictionary(m => (m.Date, m.Meal));
        var now = time.GetUtcNow();
        foreach (var ((date, meal), food) in cleaned)
        {
            var item = stored.GetValueOrDefault((date, meal));
            if (food is null)
            {
                if (item is not null)
                {
                    db.MenuItems.Remove(item);
                }
            }
            else if (item is null)
            {
                db.MenuItems.Add(new MenuItem
                {
                    Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centreId,
                    Date = date, Meal = meal, Food = food, CreatedAtUtc = now,
                });
            }
            else if (item.Food != food)
            {
                item.Food = food;
            }
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Someone else saved the same meal at the same moment.
            return Words.Of("Someone else changed this week's menu at the same time. Load it again and check it.");
        }
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>A centre's menu on one day, for its classroom tablets.</summary>
    public static async Task<IReadOnlyList<Alaga.Shared.Classroom.MenuMeal>> DayAsync(
        AlagaDbContext db, Guid centreId, DateOnly date, CancellationToken cancellationToken = default) =>
        (await db.MenuItems.AsNoTracking()
            .Where(m => m.CentreId == centreId && m.Date == date)
            .Select(m => new { m.Meal, m.Food })
            .ToListAsync(cancellationToken))
        .OrderBy(m => m.Meal)
        .Select(m => new Alaga.Shared.Classroom.MenuMeal(m.Meal, m.Food))
        .ToList();

    private void Check(Guid centreId, DateOnly monday)
    {
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of(NotAllowed));
        }
        if (monday.DayOfWeek != DayOfWeek.Monday)
        {
            throw new ArgumentException("A menu week starts on a Monday.", nameof(monday));
        }
    }
}
