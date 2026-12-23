using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Children;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Menus;

/// <summary>A meal on the menu that may go against a child's allergy or dietary need.</summary>
public sealed record MenuConflictRow(DateOnly Date, MealKind Meal, string Food, Guid ChildId, string ChildName, string? RoomName, MenuConflict Conflict);

/// <summary>Who published a month to families, and when (in the centre's time).</summary>
public sealed record MenuPublished(DateTimeOffset At, string ByName);

/// <summary>A centre's menu for a month as the office sees it: the meals, the possible conflicts, and whether families see it.</summary>
public sealed record MenuMonthView(
    Guid CentreId, string CentreName, DateOnly Month, IReadOnlyList<MenuCell> Meals, IReadOnlyList<MenuConflictRow> Conflicts, MenuPublished? Published)
{
    public string MonthText => MenuMonths.MonthText(Month);
}

/// <summary>A published month as a family sees it: their centre's meals, and the ones that may go against their own children's alerts.</summary>
/// <param name="Closed">Why the centre is closed on days it is, for all of their children (gaps in the plan, task 7): no meal is shown then.</param>
public sealed record FamilyMenuMonth(
    string CentreName, DateOnly Month, IReadOnlyList<MenuCell> Meals, IReadOnlyList<MenuConflictRow> Conflicts, IReadOnlyDictionary<DateOnly, string> Closed, DateOnly Today)
{
    public string MonthText => MenuMonths.MonthText(Month);
}

/// <summary>
/// Monthly menus (Milestone 2.6, task 1). The office sees a centre's month with every meal that may
/// go against a child's allergy or dietary need (<see cref="MenuConflicts"/>): the children at the
/// centre who have started by that day, wherever their room. The centre's menu managers publish a
/// month, and from then its families see it, this month's and next month's, with the meals that may
/// go against their own children flagged. Meals are still entered a week at a time
/// (<see cref="MenuService"/>); a change after publishing reaches families at once. O. Reg. 137/15,
/// s. 43(1) has the centre post the menus for the current and following week where they can be seen,
/// and s. 43(2) keep them 30 days after (checked on e-Laws, Dec 6, 2026): posting at the centre is
/// still the centre's, and Alaga never deletes a menu.
/// </summary>
public sealed class MenuMonths(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, FamilyService family)
{
    public const string NotAllowed = "You can't publish the menu at this centre.";

    public static string MonthText(DateOnly month) => Dates.Format(month, "MMMM yyyy");

    /// <summary>The first day of the month a date is in.</summary>
    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);

    /// <summary>A centre's month for its menu managers.</summary>
    public async Task<MenuMonthView> MonthAsync(Guid centreId, DateOnly month, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId))
        {
            throw new SetupRefusedException(Words.Of("You can't see the menu at this centre."));
        }
        month = MonthOf(month);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new SetupRefusedException(Words.Of("You can't see the menu at this centre."));
        var meals = await MealsAsync(db, centreId, month, cancellationToken);
        var conflicts = await ConflictsAsync(db, centreId, meals, childIds: null, cancellationToken);
        var published = await db.MenuPublications.AsNoTracking()
            .Where(p => p.CentreId == centreId && p.Month == month)
            .Select(p => new { p.PublishedAtUtc, p.PublishedByName })
            .SingleOrDefaultAsync(cancellationToken);
        var zone = CentreTime.Zone(centre.TimeZoneId);
        return new MenuMonthView(centre.Id, centre.Name, month, meals, conflicts,
            published is null ? null : new MenuPublished(TimeZoneInfo.ConvertTime(published.PublishedAtUtc, zone), published.PublishedByName));
    }

    /// <summary>Publishes a centre's month to its families. Returns what is wrong, or null when it is published.</summary>
    public async Task<string?> PublishAsync(Guid centreId, DateOnly month, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId))
        {
            return Words.Of(NotAllowed);
        }
        month = MonthOf(month);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Words.Of(NotAllowed);
        }
        if (await db.MenuPublications.AnyAsync(p => p.CentreId == centreId && p.Month == month, cancellationToken))
        {
            return Words.Of("{0} is already published.", MonthText(month));
        }
        var next = month.AddMonths(1);
        if (!await db.MenuItems.AnyAsync(m => m.CentreId == centreId && m.Date >= month && m.Date < next, cancellationToken))
        {
            return Words.Of("There's no menu for {0} yet. Enter its weeks first.", MonthText(month));
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        db.MenuPublications.Add(new MenuPublication
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centreId, Month = month,
            PublishedAtUtc = time.GetUtcNow(), PublishedByName = name[..Math.Min(name.Length, MenuPublication.MaxNameLength)],
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Someone else published it at the same moment.
            return Words.Of("{0} is already published.", MonthText(month));
        }
        return null;
    }

    /// <summary>
    /// The signed-in parent's menus: for each centre of their children, this month and next month
    /// at the centre, where published.
    /// </summary>
    public async Task<IReadOnlyList<FamilyMenuMonth>> FamilyAsync(CancellationToken cancellationToken = default)
    {
        var links = await family.MyLinksAsync(childId: null, cancellationToken);
        if (links.Count == 0)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var result = new List<FamilyMenuMonth>();
        foreach (var centre in links.Select(l => l.Child.Centre).DistinctBy(c => c.Id).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var today = CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);
            var mine = links.Where(l => l.Child.CentreId == centre.Id).Select(l => l.ChildId).ToList();
            foreach (var month in new[] { MonthOf(today), MonthOf(today).AddMonths(1) })
            {
                if (!await db.MenuPublications.AnyAsync(p => p.CentreId == centre.Id && p.Month == month, cancellationToken))
                {
                    continue;
                }
                var closed = await ClosedAsync(db, centre.Id, month, [.. links.Where(l => l.Child.CentreId == centre.Id).Select(l => l.Child.RoomId)], cancellationToken);
                var meals = (await MealsAsync(db, centre.Id, month, cancellationToken)).Where(m => !closed.ContainsKey(m.Date)).ToList();
                result.Add(new FamilyMenuMonth(centre.Name, month, meals, await ConflictsAsync(db, centre.Id, meals, mine, cancellationToken), closed, today));
            }
        }
        return result;
    }

    /// <summary>The days of a month on which every one of some children's rooms is closed, with why.</summary>
    private static async Task<IReadOnlyDictionary<DateOnly, string>> ClosedAsync(
        AlagaDbContext db, Guid centreId, DateOnly month, IReadOnlyList<Guid?> roomIds, CancellationToken cancellationToken)
    {
        var last = month.AddMonths(1).AddDays(-1);
        var calendar = await CalendarService.OfAsync(db, centreId, month, last, cancellationToken);
        return Enumerable.Range(0, last.Day).Select(month.AddDays)
            .Where(day => roomIds.All(room => calendar.IsClosed(day, room)))
            .ToDictionary(day => day, day => CalendarWords.What(calendar.Closing(day, roomIds[0])!));
    }

    private static async Task<IReadOnlyList<MenuCell>> MealsAsync(AlagaDbContext db, Guid centreId, DateOnly month, CancellationToken cancellationToken)
    {
        var next = month.AddMonths(1);
        return (await db.MenuItems.AsNoTracking()
                .Where(m => m.CentreId == centreId && m.Date >= month && m.Date < next)
                .Select(m => new { m.Date, m.Meal, m.Food })
                .ToListAsync(cancellationToken))
            .OrderBy(m => m.Date).ThenBy(m => m.Meal)
            .Select(m => new MenuCell(m.Date, m.Meal, m.Food))
            .ToList();
    }

    /// <summary>
    /// Each meal that may go against an allergy or dietary need of a child at the centre who has
    /// started by its day (or has no start date), or only of the given children.
    /// </summary>
    private static async Task<IReadOnlyList<MenuConflictRow>> ConflictsAsync(
        AlagaDbContext db, Guid centreId, IReadOnlyList<MenuCell> meals, IReadOnlyCollection<Guid>? childIds, CancellationToken cancellationToken)
    {
        if (meals.Count == 0)
        {
            return [];
        }
        var query = db.Children.AsNoTracking().Where(c => c.CentreId == centreId
            && c.HealthAlerts.Any(a => a.Kind == HealthAlertKind.Allergy || a.Kind == HealthAlertKind.DietaryNeed));
        if (childIds is not null)
        {
            query = query.Where(c => childIds.Contains(c.Id));
        }
        var children = await query.Include(c => c.HealthAlerts).Include(c => c.Room).AsSplitQuery().ToListAsync(cancellationToken);
        var rows = new List<MenuConflictRow>();
        foreach (var meal in meals)
        {
            foreach (var child in children.Where(c => c.StartDate is null || c.StartDate <= meal.Date).OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase))
            {
                var badges = ChildrenService.BadgesFor(child.HealthAlerts.Select(a => (a.Name, a.IsSevere, a.Kind)));
                foreach (var conflict in MenuConflicts.Find(meal.Food, badges))
                {
                    rows.Add(new MenuConflictRow(meal.Date, meal.Meal, meal.Food!, child.Id, child.DisplayName, child.Room?.Name, conflict));
                }
            }
        }
        return rows;
    }
}
