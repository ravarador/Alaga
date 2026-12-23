using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Dashboard;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Localization;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.3, task 2: the organisation dashboard against SQL Server. An organisation with three
/// centres: North has a child who has started, one still to start, and a morning's attendance that
/// was out of ratio for half an hour; East has a child and no attendance; West has a child and no
/// rooms. The owner sees all three, a regional manager for North and East sees those two, a
/// director sees their own centre, and an educator sees none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OrganisationDashboardDatabaseTests(AspireAppFixture fixture)
{
    // Tuesday, November 10, 2026, 10:00 in Toronto (EST, UTC-5).
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 15, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Centres(Guid OrganisationId, Guid North, Guid East, Guid West);

    private async Task<Centres> OrganisationAsync()
    {
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = "Dashboard Org", CreatedAtUtc = Now };
        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            system.Add(organisation);
            await system.SaveChangesAsync();
        }
        var id = organisation.Id;
        Centre Centre(string name) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = name, TimeZoneId = "America/Toronto",
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0), CreatedAtUtc = Now,
        };
        var (north, east, west) = (Centre("North"), Centre("East"), Centre("West"));
        var northRoom = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = north.Id, Name = "Owls", AgeGroup = AgeGroup.Preschool, LicensedCapacity = 16, CreatedAtUtc = Now };
        var eastRoom = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = east.Id, Name = "Cubs", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10, CreatedAtUtc = Now };
        Child Child(Centre centre, Room? room, string name, DateOnly? startDate = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room?.Id,
            FirstName = name, LastName = "Dash", DateOfBirth = new DateOnly(2023, 3, 1), StartDate = startDate, CreatedAtUtc = Now,
        };
        var nora = Child(north, northRoom, "Nora");
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = north.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee,
            Qualification = StaffQualification.RegisteredEarlyChildhoodEducator, CreatedAtUtc = Now,
        };
        AttendanceEvent Event(AttendanceKind kind, int hourUtc, int minute, Guid? child = null, Guid? staff = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = north.Id, Kind = kind, ChildId = child, StaffMemberId = staff,
            RoomId = kind is AttendanceKind.ChildCheckedIn or AttendanceKind.StaffSignedIn ? northRoom.Id : null,
            OccurredAtUtc = new DateTimeOffset(2026, 11, 10, hourUtc, minute, 0, TimeSpan.Zero),
            ReceivedAtUtc = new DateTimeOffset(2026, 11, 10, hourUtc, minute, 0, TimeSpan.Zero),
        };

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(id));
        db.Centres.AddRange(north, east, west);
        db.Rooms.AddRange(northRoom, eastRoom);
        db.Children.AddRange(nora, Child(north, northRoom, "Noah", startDate: new DateOnly(2026, 12, 1)), Child(east, eastRoom, "Ethan"), Child(west, null, "Wren"));
        db.Staff.Add(grace);
        // A cook, who never signs in to a room, doesn't stop the ratios being worked out.
        db.Staff.Add(new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = north.Id, FullName = "Carlos Cook", Kind = StaffKind.Other, CreatedAtUtc = Now });
        // Nora arrives at 9:00 with no one signed in to the Owls; Grace signs in at 9:30.
        db.AttendanceEvents.AddRange(
            Event(AttendanceKind.ChildCheckedIn, 14, 0, child: nora.Id),
            Event(AttendanceKind.StaffSignedIn, 14, 30, staff: grace.Id),
            // After now: not counted yet.
            Event(AttendanceKind.StaffSignedOut, 16, 0, staff: grace.Id));
        await db.SaveChangesAsync();
        return new Centres(id, north.Id, east.Id, west.Id);
    }

    private OrganisationDashboardService Dashboard(ClaimsPrincipal user) => new(
        new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now),
        new InspectionService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now)));

    private static ClaimsPrincipal RegionalManager(Guid organisationId, params Guid[] centres) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(AlagaClaims.DisplayName, "Rosa Regional"),
            new Claim(AlagaClaims.OrganisationId, organisationId.ToString()),
            .. centres.Select(c => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.RegionalManager, c))),
        ],
        authenticationType: "Test"));

    /// <summary>
    /// Alberta plan, task 4: a Calgary room's ratios this month follow the naps its educators logged,
    /// as corrected. Seven two-year-olds need two staff awake (1:6) and one asleep (1:12).
    /// </summary>
    [Fact]
    public async Task ACalgaryCentresRatios_FollowTheNapsLogged_AndTheirCorrections()
    {
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = "Calgary Dashboard", CreatedAtUtc = Now };
        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            system.Add(organisation);
            await system.SaveChangesAsync();
        }
        var id = organisation.Id;
        var calgary = new Centre
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = "Calgary", Province = Provinces.Alberta, TimeZoneId = "America/Edmonton",
            OpensAt = new TimeOnly(7, 0), ClosesAt = new TimeOnly(18, 0), CreatedAtUtc = Now,
        };
        var poplar = new Room { Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, Name = "Poplar", AgeGroup = AgeGroup.DayCare19MonthsTo2Years, LicensedCapacity = 12, CreatedAtUtc = Now };
        var twos = Enumerable.Range(1, 7).Select(i => new Child
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, RoomId = poplar.Id,
            FirstName = $"Two {i}", LastName = "Dash", DateOfBirth = new DateOnly(2024, 6, 1), CreatedAtUtc = Now,
        }).ToList();
        var grace = new StaffMember { Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, FullName = "Grace Mensah", Kind = StaffKind.Employee, CreatedAtUtc = Now };
        // 10:00 in Toronto is 9:00 in Calgary, on UTC-6 all year.
        static DateTimeOffset At(int hour, int minute) => new(2026, 11, 10, hour + 6, minute, 0, TimeSpan.Zero);
        AttendanceEvent Arrived(Guid? child, Guid? staff) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, RoomId = poplar.Id, ChildId = child, StaffMemberId = staff,
            Kind = child is null ? AttendanceKind.StaffSignedIn : AttendanceKind.ChildCheckedIn, OccurredAtUtc = At(8, 0), ReceivedAtUtc = At(8, 0),
        };
        ReportEntry Entry(Child child, ReportEntryKind kind, DateTimeOffset at, DateTimeOffset? from = null, DateTimeOffset? until = null, Guid? replaces = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, ChildId = child.Id, Kind = kind,
            OccurredAtUtc = at, ReceivedAtUtc = at, StartedAtUtc = from, EndedAtUtc = until, ReplacesEntryId = replaces,
        };
        var naps = twos.Select(c => Entry(c, ReportEntryKind.Nap, At(8, 15), At(8, 15))).ToList();
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(id)))
        {
            db.Add(calgary);
            db.Add(poplar);
            db.AddRange(twos);
            db.Add(grace);
            db.Add(Arrived(null, grace.Id));
            db.AddRange(twos.Select(c => Arrived(c.Id, null)));
            db.AddRange(naps);
            // The first child woke at 8:40: the nap is saved again with its end.
            db.Add(Entry(twos[0], ReportEntryKind.Nap, At(8, 40), At(8, 15), At(8, 40), naps[0].Id));
            await db.SaveChangesAsync();
        }
        var owner = SignedInDatabase.Person(id, Role.Owner, centreId: null);

        // 8:00 awake, 8:15 and 8:30 all asleep, 8:45 and 9:00 (now) with one child up.
        Assert.Equal(new RatioCompliance(5, 3), Assert.Single(await Dashboard(owner).CentresAsync()).Ratio);

        // The second child's nap was logged by mistake and taken out: not everyone was ever asleep.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(id)))
        {
            db.Add(Entry(twos[1], ReportEntryKind.Removed, At(8, 55), replaces: naps[1].Id));
            await db.SaveChangesAsync();
        }
        Assert.Equal(new RatioCompliance(5, 5), Assert.Single(await Dashboard(owner).CentresAsync()).Ratio);
    }

    [Fact]
    public async Task TheOwner_SeesEachCentre_SideBySide()
    {
        var centres = await OrganisationAsync();
        var owner = SignedInDatabase.Person(centres.OrganisationId, Role.Owner, centreId: null);

        var lines = await Dashboard(owner).CentresAsync();

        Assert.Equal(["East", "North", "West"], lines.Select(l => l.Name));
        var (east, north, west) = (lines[0], lines[1], lines[2]);
        Assert.Equal((new DateOnly(2026, 11, 10), new DateOnly(2026, 11, 1)), (north.Today, north.MonthStart));

        // Enrollment: Noah starts in December, so he is to start, not enrolled.
        Assert.Equal((1, 1, 16), (north.Enrolled, north.StartingLater, north.LicensedPlaces));
        Assert.Equal("1 of 16 places (6%)", north.PlacesText);
        Assert.Equal("1 of 10 places (10%)", east.PlacesText);
        Assert.Equal("Places occupées\u00a0: 1 sur 10 (10\u00a0%)", Languages.In("fr", () => east.PlacesText));
        Assert.Equal("1 enrolled, no rooms yet", west.PlacesText);

        // Ratios: Nora alone at 9:00 and 9:15, with Grace at 9:30, 9:45 and 10:00 (now).
        Assert.Equal(new RatioCompliance(5, 2), north.Ratio);
        Assert.Equal("60% in ratio: over at 2 of 5 quarter hours", north.Ratio.Text);
        Assert.Equal("No children checked in yet", east.Ratio.Text);
        Assert.Equal("No children checked in yet", west.Ratio.Text);

        // Staff checks and records to follow up are the inspection dashboard's, for each centre.
        var inspection = new InspectionService(new SignedInDatabase(fixture, owner), new CurrentUser { User = owner }, new FixedTime(Now));
        foreach (var line in lines)
        {
            var found = (await inspection.DashboardAsync(line.CentreId, InspectionRules.DefaultFrom(line.Today), line.Today))!;
            Assert.Equal((found.Credentials.Sum(c => c.Flagged.Count), found.Count), (line.StaffChecks, line.InspectionGaps));
        }
        Assert.True(north.StaffChecks > 0, "Grace has no police check or first aid on record.");
        Assert.Equal(0, east.StaffChecks);
        Assert.True(west.InspectionGaps > 0, "Wren has no immunization record.");
    }

    [Fact]
    public async Task OthersSee_OnlyTheCentresTheyManage()
    {
        var centres = await OrganisationAsync();

        var regional = await Dashboard(RegionalManager(centres.OrganisationId, centres.North, centres.East)).CentresAsync();
        Assert.Equal(["East", "North"], regional.Select(l => l.Name));
        Assert.Equal("60% in ratio: over at 2 of 5 quarter hours", regional[1].Ratio.Text);

        var director = await Dashboard(SignedInDatabase.Person(centres.OrganisationId, Role.Director, centres.West)).CentresAsync();
        Assert.Equal(["West"], director.Select(l => l.Name));

        Assert.Empty(await Dashboard(SignedInDatabase.Person(centres.OrganisationId, Role.Educator, centres.North)).CentresAsync());

        // Another organisation's owner sees none of these centres.
        var other = await Dashboard(SignedInDatabase.Person(Guid.NewGuid(), Role.Owner, centreId: null)).CentresAsync();
        Assert.DoesNotContain(other, l => l.CentreId == centres.North || l.CentreId == centres.East || l.CentreId == centres.West);
    }
}
