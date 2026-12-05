using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Menus;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 3: centres' menus stored through <see cref="MenuService"/> in the real SQL
/// Server. A week is saved, changed and cleared meal by meal; only the people who set up a
/// centre's rooms change its menu; one lunch a day at a centre; each organisation's menus stay
/// apart; every change is in the audit log; saving tells the centre's tablets.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MenuDatabaseTests(AspireAppFixture fixture)
{
    private static readonly DateOnly Monday = new(2026, 12, 7);

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west);
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? centreId, string? name = null) =>
        SignedInDatabase.Person(place.Organisation.Id, role, centreId, name);

    private MenuService MenusFor(ClaimsPrincipal user, ClassroomChanges? changes = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, changes);

    [Fact]
    public async Task AWeek_IsSaved_ChangedAndClearedMealByMeal_AndTheTabletsAreTold()
    {
        var place = await SavedPlaceAsync("Menus saved");
        var changes = new ClassroomChanges();
        var told = 0;
        using var watching = changes.Watch(place.Centre.Id, () =>
        {
            Interlocked.Increment(ref told);
            return Task.CompletedTask;
        });
        var menus = MenusFor(Person(place, Role.Director, place.Centre.Id), changes);

        Assert.Null(await menus.SaveWeekAsync(place.Centre.Id, Monday,
        [
            new MenuCell(Monday, MealKind.Lunch, "  Chicken, rice and peas "),
            new MenuCell(Monday, MealKind.AfternoonSnack, "Apple slices"),
            new MenuCell(Monday.AddDays(1), MealKind.Lunch, "Pasta"),
            new MenuCell(Monday.AddDays(2), MealKind.Lunch, null),
        ]));
        var week = await menus.WeekAsync(place.Centre.Id, Monday);
        Assert.Equal(
            [
                new MenuCell(Monday, MealKind.Lunch, "Chicken, rice and peas"),
                new MenuCell(Monday, MealKind.AfternoonSnack, "Apple slices"),
                new MenuCell(Monday.AddDays(1), MealKind.Lunch, "Pasta"),
            ],
            week.Cells);
        Assert.Equal(1, told);

        // Tuesday's lunch changes, Monday's snack comes off, and the rest stays as it was.
        Assert.Null(await menus.SaveWeekAsync(place.Centre.Id, Monday,
        [
            new MenuCell(Monday.AddDays(1), MealKind.Lunch, "Lentil soup"),
            new MenuCell(Monday, MealKind.AfternoonSnack, " "),
        ]));
        week = await menus.WeekAsync(place.Centre.Id, Monday);
        Assert.Equal(
            [new MenuCell(Monday, MealKind.Lunch, "Chicken, rice and peas"), new MenuCell(Monday.AddDays(1), MealKind.Lunch, "Lentil soup")],
            week.Cells);
        Assert.Empty((await menus.WeekAsync(place.Centre.Id, Monday.AddDays(7))).Cells);

        // A tablet reads the day's menu.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(
            [new Alaga.Shared.Classroom.MenuMeal(MealKind.Lunch, "Lentil soup")],
            await MenuService.DayAsync(db, place.Centre.Id, Monday.AddDays(1)));
    }

    [Fact]
    public async Task AWeekWithADayOutsideIt_OrFoodTooLong_IsRefused_AndNothingIsSaved()
    {
        var place = await SavedPlaceAsync("Menus refused");
        var menus = MenusFor(Person(place, Role.Owner, null));

        Assert.Equal(
            "2026-12-14 isn't in the week of December 7, 2026.",
            await menus.SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, "Pasta"), new MenuCell(Monday.AddDays(7), MealKind.Lunch, "Soup")]));
        Assert.Equal(
            "The lunch on Monday is longer than 200 characters.",
            await menus.SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, new string('x', 201))]));
        Assert.Equal("A menu week starts on a Monday.", await menus.SaveWeekAsync(place.Centre.Id, Monday.AddDays(1), []));
        Assert.Empty((await menus.WeekAsync(place.Centre.Id, Monday)).Cells);
    }

    [Fact]
    public async Task OnlyThePeopleWhoSetUpTheCentre_ChangeItsMenu()
    {
        var place = await SavedPlaceAsync("Menus allowed");
        var westDirector = MenusFor(Person(place, Role.Director, place.West.Id));
        var lunch = new MenuCell(Monday, MealKind.Lunch, "Pasta");

        Assert.Equal(["Menus allowed west"], (await westDirector.CentresAsync()).Select(c => c.Name));
        Assert.Equal(["Menus allowed main", "Menus allowed west"], (await MenusFor(Person(place, Role.RegionalManager, null)).CentresAsync()).Select(c => c.Name));
        Assert.Equal("You can't change the menu at this centre.", await westDirector.SaveWeekAsync(place.Centre.Id, Monday, [lunch]));
        await Assert.ThrowsAsync<SetupRefusedException>(() => westDirector.WeekAsync(place.Centre.Id, Monday));
        foreach (var role in new[] { Role.Educator, Role.BillingAdmin, Role.Parent })
        {
            var someone = MenusFor(Person(place, role, role == Role.BillingAdmin ? null : place.Centre.Id));
            Assert.Empty(await someone.CentresAsync());
            Assert.Equal("You can't change the menu at this centre.", await someone.SaveWeekAsync(place.Centre.Id, Monday, [lunch]));
        }
        Assert.Null(await MenusFor(Person(place, Role.Director, place.Centre.Id)).SaveWeekAsync(place.Centre.Id, Monday, [lunch]));
    }

    [Fact]
    public async Task OneLunchADayAtACentre_AndEmptyFood_AreRefusedByTheDatabaseToo()
    {
        var place = await SavedPlaceAsync("Menus unique");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        MenuItem Item(string food) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Date = Monday,
            Meal = MealKind.Lunch, Food = food, CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        db.MenuItems.Add(Item("Pasta"));
        await db.SaveChangesAsync();

        db.MenuItems.Add(Item("Soup"));
        var twice = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("IX_MenuItems_CentreId_Date_Meal", twice.InnerException!.Message);
        db.ChangeTracker.Clear();

        var empty = Item("");
        empty.Date = Monday.AddDays(1);
        db.MenuItems.Add(empty);
        var blank = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_MenuItems_Food", blank.InnerException!.Message);
    }

    [Fact]
    public async Task AnotherOrganisation_CantSeeOrChangeTheMenu_AndTheDatabaseKeepsThemApart()
    {
        var place = await SavedPlaceAsync("Menus ours");
        var other = await SavedPlaceAsync("Menus theirs");
        Assert.Null(await MenusFor(Person(place, Role.Owner, null)).SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, "Pasta")]));

        var outsider = MenusFor(Person(other, Role.Owner, null));
        Assert.DoesNotContain(await outsider.CentresAsync(), c => c.Id == place.Centre.Id);
        Assert.Equal("You can't change the menu at this centre.", await outsider.SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, "Soup")]));

        // Even past the app's own filter, row-level security hides the row; and the context refuses one written for another organisation.
        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.MenuItems.IgnoreQueryFilters().CountAsync(m => m.CentreId == place.Centre.Id));
        theirs.MenuItems.Add(new MenuItem
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Date = Monday.AddDays(1),
            Meal = MealKind.Lunch, Food = "Planted", CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }

    [Fact]
    public async Task EachChange_IsInTheAuditLog_InWords()
    {
        var place = await SavedPlaceAsync("Menus audited");
        var director = Person(place, Role.Director, place.Centre.Id, "Dana Director");
        var menus = MenusFor(director);
        await menus.SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, "Pasta")]);
        await menus.SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, "Lentil soup")]);
        await menus.SaveWeekAsync(place.Centre.Id, Monday, [new MenuCell(Monday, MealKind.Lunch, null)]);

        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);

        var menuLines = lines.Where(e => e.Summary.Contains("menu item", StringComparison.Ordinal)).ToList();
        Assert.Equal(["Removed menu item Lentil soup", "Changed menu item Lentil soup", "Added menu item Pasta"], menuLines.Select(e => e.Summary));
        Assert.Equal(["Day: Monday, December 7, 2026", "Meal: Lunch"], menuLines[2].Details);
        Assert.Equal(["Food: Pasta → Lentil soup"], menuLines[1].Details);
        Assert.All(menuLines, e => Assert.Equal("Dana Director", e.Who));
    }
}
