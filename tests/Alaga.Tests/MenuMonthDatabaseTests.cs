using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Children;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Menus;
using Alaga.Web.Photos;
using Alaga.Web.Setup;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.6, task 1: monthly menus against SQL Server. The office sees each meal of a month
/// that may go against an allergy or dietary need of a child who has started by that day; the
/// centre's managers publish a month, once, and the database keeps it published; families see the
/// published months, this one and next, with only their own children's conflicts; another
/// organisation sees nothing and can't publish here.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MenuMonthDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private static readonly DateOnly March = new(2027, 3, 1);

    // March 10, 2027, at noon in Toronto (daylight time from March 14).
    private static readonly TimeProvider InMarch = new FixedTime(new DateTimeOffset(2027, 3, 10, 17, 0, 0, TimeSpan.Zero));

    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room, Child Ava, Child Ben, Child Cal, Guid AvaParent);

    /// <summary>
    /// A centre with three children: Ava, severely allergic to peanuts, whose parent has an account;
    /// Ben, who eats no pork and starts on March 15; Cal, with asthma. Its March menu has peanut butter
    /// toast on the 1st and a ham sandwich on the 2nd and the 22nd.
    /// </summary>
    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        Child NewChild(string first, DateOnly? start) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id, FirstName = first, LastName = "Test",
            DateOfBirth = new DateOnly(2025, 1, 1), StartDate = start, CreatedAtUtc = now,
        };
        var ava = NewChild("Ava", null);
        var ben = NewChild("Ben", new DateOnly(2027, 3, 15));
        var cal = NewChild("Cal", null);
        var email = $"ava-parent-{Guid.NewGuid():N}@family.example";
        var user = new AlagaUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = "Ana Test", CreatedAtUtc = now };
        Assert.True((await identity.CreateScope().ServiceProvider.GetRequiredService<UserManager<AlagaUser>>().CreateAsync(user)).Succeeded);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room, ava, ben, cal);
        HealthAlert Alert(Child child, HealthAlertKind kind, string alert, bool severe) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, Kind = kind, Name = alert, IsSevere = severe, CreatedAtUtc = now,
        };
        db.AddRange(
            Alert(ava, HealthAlertKind.Allergy, "Peanuts", true),
            Alert(ben, HealthAlertKind.DietaryNeed, "No pork", false),
            Alert(cal, HealthAlertKind.MedicalCondition, "Asthma", false));
        var contact = new Contact { Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = "Ana Test", Email = email, UserId = user.Id, CreatedAtUtc = now };
        db.Add(contact);
        db.Add(new ChildContact
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = ava.Id, ContactId = contact.Id, Relationship = "Mother",
            IsGuardian = true, Pickup = PickupPermission.MayPickUp, CreatedAtUtc = now,
        });
        MenuItem Meal(DateOnly date, string food) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Date = date, Meal = MealKind.Lunch, Food = food, CreatedAtUtc = now,
        };
        db.AddRange(Meal(March, "Peanut butter toast"), Meal(March.AddDays(1), "Ham sandwich"), Meal(March.AddDays(21), "Ham sandwich"),
            Meal(March.AddDays(2), "Apple slices"));
        await db.SaveChangesAsync();
        return new Place(organisation, centre, room, ava, ben, cal, user.Id);
    }

    private MenuMonths Months(ClaimsPrincipal user, TimeProvider? time = null)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, time ?? TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new MenuMonths(database, currentUser, time ?? TimeProvider.System, new FamilyService(database, currentUser, children, Links, time ?? TimeProvider.System));
    }

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director");

    private static ClaimsPrincipal Parent(Place place) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, place.AvaParent.ToString()),
            new Claim(AlagaClaims.DisplayName, "Ana Test"),
            new Claim(AlagaClaims.OrganisationId, place.Organisation.Id.ToString()),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.Parent, place.Centre.Id)),
        ],
        authenticationType: "Test"));

    [Fact]
    public async Task TheMonth_FlagsEachMealThatMayGoAgainstAStartedChild()
    {
        var place = await SavedPlaceAsync("Menu month");

        var month = await Months(Director(place)).MonthAsync(place.Centre.Id, March.AddDays(9));

        Assert.Equal((March, "March 2027", 4, (MenuPublished?)null), (month.Month, month.MonthText, month.Meals.Count, month.Published));
        Assert.Equal(
        [
            (March, "Peanut butter toast", "Ava Test", "Peanuts", true, "peanut"),
            // Ben starts on the 15th, so the ham on the 2nd isn't his; the ham on the 22nd is.
            (March.AddDays(21), "Ham sandwich", "Ben Test", "No pork", false, "ham"),
        ], month.Conflicts.Select(c => (c.Date, c.Food, c.ChildName, c.Conflict.AlertName, c.Conflict.IsSevere, c.Conflict.Word)).ToList());
        Assert.All(month.Conflicts, c => Assert.Equal("Busy Bees", c.RoomName));
    }

    [Fact]
    public async Task TheManagers_PublishAMonthOnce_AndTheDatabaseKeepsItPublished()
    {
        var place = await SavedPlaceAsync("Menu publish");
        var educator = SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id);
        Assert.Equal(MenuMonths.NotAllowed, await Months(educator).PublishAsync(place.Centre.Id, March));
        await Assert.ThrowsAsync<SetupRefusedException>(() => Months(educator).MonthAsync(place.Centre.Id, March));

        var director = Months(Director(place));
        Assert.Equal("There's no menu for April 2027 yet. Enter its weeks first.", await director.PublishAsync(place.Centre.Id, March.AddMonths(1)));
        Assert.Null(await director.PublishAsync(place.Centre.Id, March.AddDays(20)));
        Assert.Equal("March 2027 is already published.", await director.PublishAsync(place.Centre.Id, March));
        var published = (await director.MonthAsync(place.Centre.Id, March)).Published;
        Assert.Equal("Dana Director", published!.ByName);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var row = await db.MenuPublications.SingleAsync(p => p.CentreId == place.Centre.Id);
        Assert.Equal(March, row.Month);
        Assert.Equal("Dana Director", (await db.AuditLog.SingleAsync(e => e.EntityType == "MenuPublication" && e.EntityId == row.Id.ToString())).ActorName);
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM MenuPublications WHERE Id = {row.Id}"));
        Assert.Equal(51000, error.Number);
        // Only the first day of a month.
        db.MenuPublications.Add(new MenuPublication
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Month = March.AddDays(1),
            PublishedAtUtc = DateTimeOffset.UtcNow, PublishedByName = "Test",
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task AFamily_SeesPublishedMonths_WithOnlyTheirOwnChildsConflicts()
    {
        var place = await SavedPlaceAsync("Menu family");
        var parent = Months(Parent(place), InMarch);
        Assert.Empty(await parent.FamilyAsync());

        Assert.Null(await Months(Director(place)).PublishAsync(place.Centre.Id, March));
        var month = Assert.Single(await parent.FamilyAsync());
        Assert.Equal((place.Centre.Name, March, 4), (month.CentreName, month.Month, month.Meals.Count));
        var conflict = Assert.Single(month.Conflicts);
        Assert.Equal(("Ava Test", "Peanuts", "Peanut butter toast"), (conflict.ChildName, conflict.Conflict.AlertName, conflict.Food));

        // Next month, once published, shows too; a month further on doesn't.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            foreach (var first in new[] { March.AddMonths(1), March.AddMonths(2) })
            {
                db.MenuItems.Add(new MenuItem
                {
                    Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Date = first, Meal = MealKind.Lunch,
                    Food = "Pasta", CreatedAtUtc = DateTimeOffset.UtcNow,
                });
            }
            await db.SaveChangesAsync();
        }
        Assert.Null(await Months(Director(place)).PublishAsync(place.Centre.Id, March.AddMonths(1)));
        Assert.Null(await Months(Director(place)).PublishAsync(place.Centre.Id, March.AddMonths(2)));
        Assert.Equal([March, March.AddMonths(1)], (await parent.FamilyAsync()).Select(m => m.Month));

        // Someone who isn't a parent here sees no menus.
        Assert.Empty(await Months(SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Centre.Id), InMarch).FamilyAsync());
    }

    [Fact]
    public async Task AnotherOrganisation_SeesNoMenuMonths_AndCantPublishHere()
    {
        var place = await SavedPlaceAsync("Menu guarded");
        var other = await SavedPlaceAsync("Menu elsewhere");
        Assert.Null(await Months(Director(place)).PublishAsync(place.Centre.Id, March));

        var outsider = Months(Director(other));
        Assert.Equal(MenuMonths.NotAllowed, await outsider.PublishAsync(place.Centre.Id, March.AddMonths(1)));
        await Assert.ThrowsAsync<SetupRefusedException>(() => outsider.MonthAsync(place.Centre.Id, March));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.MenuPublications.CountAsync(p => p.CentreId == place.Centre.Id));
        db.MenuPublications.Add(new MenuPublication
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Month = March.AddMonths(3),
            PublishedAtUtc = DateTimeOffset.UtcNow, PublishedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
    }
}
