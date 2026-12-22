using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Shared;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Setup;
using Alaga.Web.Staff;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 1: one organisation with a centre in Toronto and one in Calgary, against SQL
/// Server. Each has its own today, is offered its own province's time zones, and shows its changes
/// in its own time. At the moment these tests use it is 12:30 AM on December 22 in Toronto, and
/// still 11:30 PM on December 21 in Calgary.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class CentreTimeDatabaseTests(AspireAppFixture fixture)
{
    private static readonly DateTimeOffset JustPastMidnightInToronto = new(2026, 12, 22, 5, 30, 0, TimeSpan.Zero);
    private static readonly DateOnly The21st = new(2026, 12, 21);
    private static readonly DateOnly The22nd = new(2026, 12, 22);

    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Organisation Organisation, Centre Toronto, Centre Calgary, Child InToronto, Child InCalgary);

    /// <summary>Two centres; at each, a child born December 22, 2025 and someone whose last day is December 21, 2026.</summary>
    private async Task<Place> TwoCentresAsync(string name)
    {
        var made = new DateTimeOffset(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = made };
        var toronto = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} Toronto", CreatedAtUtc = made };
        var calgary = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} Calgary", Province = Provinces.Alberta,
            TimeZoneId = "America/Edmonton", CreatedAtUtc = made.AddDays(1),
        };
        Child Born(Centre centre, string first) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FirstName = first, LastName = "Test",
            DateOfBirth = new DateOnly(2025, 12, 22), CreatedAtUtc = made,
        };
        StaffMember Leaving(Centre centre) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Lee Leaving", EndDate = The21st, CreatedAtUtc = made,
        };
        var place = new Place(organisation, toronto, calgary, Born(toronto, "Tara"), Born(calgary, "Cole"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, toronto, calgary, place.InToronto, place.InCalgary, Leaving(toronto), Leaving(calgary));
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, centreId: null, "Olive Owner");

    private ChildrenService Children(ClaimsPrincipal user) => new(
        new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(JustPastMidnightInToronto), Links, new FileSystemPhotoStore(Path.GetTempPath()));

    [Fact]
    public async Task EachCentre_HasItsOwnToday()
    {
        var place = await TwoCentresAsync("Todays");
        var owner = Owner(place);
        var children = Children(owner);

        // Tara turns one today in Toronto; Cole, born the same day, is still 11 months in Calgary.
        var list = (await children.LoadListAsync()).SelectMany(c => c.Rooms).SelectMany(r => r.Children).ToDictionary(c => c.DisplayName, c => c.AgeText);
        Assert.Equal(new Dictionary<string, string> { ["Tara Test"] = "12 months", ["Cole Test"] = "11 months" }, list);
        var tara = await children.LoadChildAsync(place.InToronto.Id);
        Assert.Equal(("America/Toronto", The22nd, "12 months"), (tara!.TimeZoneId, tara.Today, tara.AgeText));
        var cole = await children.LoadChildAsync(place.InCalgary.Id);
        Assert.Equal(("America/Edmonton", The21st, "11 months"), (cole!.TimeZoneId, cole.Today, cole.AgeText));

        // A record received on the 22nd is from tomorrow in Calgary, and so is a birth.
        Assert.Empty(await children.RecordImmunizationAsync(place.InToronto.Id, ImmunizationStatus.Record, The22nd, null, null));
        Assert.Equal(["The day received can't be in the future."],
            await children.RecordImmunizationAsync(place.InCalgary.Id, ImmunizationStatus.Record, The22nd, null, null));
        ChildInput BornToday(Centre centre) => new(centre.Id, null, "Baby", "Test", null, The22nd, null);
        await children.AddChildAsync(BornToday(place.Toronto));
        await Assert.ThrowsAsync<ChildrenRefusedException>(() => children.AddChildAsync(BornToday(place.Calgary)));

        // Lee's last day, the 21st, is over in Toronto and not yet in Calgary.
        var staff = new StaffService(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }, children, new FixedTime(JustPastMidnightInToronto));
        var centres = (await staff.LoadAsync()).ToDictionary(c => c.CentreId);
        Assert.Equal((0, 1), (centres[place.Toronto.Id].Current.Count, centres[place.Toronto.Id].Former.Count));
        Assert.Equal((1, 0), (centres[place.Calgary.Id].Current.Count, centres[place.Calgary.Id].Former.Count));
    }

    [Fact]
    public async Task ACentre_TakesOnlyItsProvincesTimeZones()
    {
        var place = await TwoCentresAsync("Zones");
        var owner = Owner(place);
        var setup = new SetupService(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }, TimeProvider.System, OfferedProvinces.Default);
        Task SetAsync(Centre centre, string zone) => setup.SetCentreHoursAsync(centre.Id, zone, new TimeOnly(7, 0), new TimeOnly(18, 0), isOpen24Hours: false);

        foreach (var (centre, zone) in new[] { (place.Toronto, "America/Edmonton"), (place.Calgary, "America/Toronto"), (place.Calgary, "America/Vancouver") })
        {
            var refused = await Assert.ThrowsAsync<SetupRefusedException>(() => SetAsync(centre, zone));
            Assert.Equal("Choose the centre's time zone.", refused.Message);
        }
        await SetAsync(place.Toronto, "America/Toronto");
        await SetAsync(place.Calgary, "America/Edmonton");

        var hours = (await setup.LoadOrganisationAsync()).Centres.ToDictionary(c => c.Id, c => c.HoursText);
        Assert.Equal("7:00 AM to 6:00 PM, Eastern time", hours[place.Toronto.Id]);
        Assert.Equal("7:00 AM to 6:00 PM, Alberta time", hours[place.Calgary.Id]);
    }

    [Fact]
    public async Task TheAuditLog_ShowsEachChange_InItsCentresTime()
    {
        var place = await TwoCentresAsync("Logs");
        var at = new DateTimeOffset(2026, 12, 21, 20, 15, 0, TimeSpan.Zero);
        var owner = Owner(place);
        // Changes that say which centre they are about, one that doesn't (the capacity alone), and one about none.
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Calgary.Id, Name = "Foothills",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 12, CreatedAtUtc = at,
        };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id), new SignedInAuditActor(new CurrentUser { User = owner }), new FixedTime(at)))
        {
            db.Rooms.Add(room);
            db.Children.Add(new Child
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Toronto.Id, FirstName = "Tess", LastName = "Test",
                DateOfBirth = new DateOnly(2024, 1, 1), CreatedAtUtc = at,
            });
            await db.SaveChangesAsync();
            room.LicensedCapacity = 10;
            await db.SaveChangesAsync();
            (await db.Organisations.SingleAsync()).Name = "Logs renamed";
            await db.SaveChangesAsync();
        }

        async Task<Dictionary<string, string>> SeenByAsync(ClaimsPrincipal user) =>
            (await new AuditLogReader(new SignedInDatabase(fixture, user), new CurrentUser { User = user }).PageAsync(beforeId: null)).Lines
                .Where(l => l.OccurredAtUtc == at)
                .ToDictionary(l => l.Summary, l => DisplayTime.Format(l.OccurredAtUtc, l.Zone));

        const string InToronto = "December 21, 2026 at 3:15 PM EST";
        const string InCalgary = "December 21, 2026 at 2:15 PM ABT";
        var all = await SeenByAsync(owner);
        Assert.Equal(new Dictionary<string, string>
        {
            // A change about no centre is in the first centre's time.
            ["Changed organisation Logs renamed"] = InToronto,
            ["Changed room Foothills"] = InCalgary,
            ["Added room Foothills"] = InCalgary,
            ["Added child Tess"] = InToronto,
        }, all);

        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Calgary.Id);
        Assert.Equal(new Dictionary<string, string> { ["Changed room Foothills"] = InCalgary, ["Added room Foothills"] = InCalgary }, await SeenByAsync(director));
    }
}
