using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Identity;
using Alaga.Web.Reports;

namespace Alaga.Tests;

/// <summary>
/// The office's attendance page against SQL Server: an organisation with a Calgary centre in the
/// middle of a Tuesday morning, one toddler too many for its educator, and a Toronto centre whose only
/// child hasn't come yet. The owner sees both, a director their own, and nobody else either of them,
/// another organisation's owner included.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class CentreTodayDatabaseTests(AspireAppFixture fixture)
{
    // Tuesday, January 12, 2027, 10:00 in Calgary (UTC-6 all year) and 11:00 in Toronto.
    private static readonly DateTimeOffset Now = new(2027, 1, 12, 16, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(int hour, int minute = 0, int day = 12) => new(2027, 1, day, hour + 6, minute, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Guid OrganisationId, Guid Calgary, Guid Toronto, Guid FirstChild);

    private async Task<Place> SavedAsync()
    {
        var id = Guid.NewGuid();
        Centre Centre(string name, string province, string zone) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, Name = name, Province = province, TimeZoneId = zone,
            OpensAt = new TimeOnly(6, 30), ClosesAt = new TimeOnly(17, 30), CreatedAtUtc = Now,
        };
        var (calgary, toronto) = (Centre("Prairie", Provinces.Alberta, "America/Edmonton"), Centre("Lakeside", Provinces.Ontario, "America/Toronto"));
        Room Room(Centre centre, string name, AgeGroup ageGroup, int capacity) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, Name = name, AgeGroup = ageGroup, LicensedCapacity = capacity, CreatedAtUtc = Now,
        };
        var (foxes, owls, bees) = (
            Room(calgary, "Foxes", AgeGroup.DayCare19MonthsTo2Years, 12), Room(calgary, "Owls", AgeGroup.DayCare4YearsAndOlder, 20), Room(toronto, "Busy Bees", AgeGroup.Toddler, 15));
        Child Child(Centre centre, Room? room, string name, DateOnly? starts = null, string? preferred = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = centre.Id, RoomId = room?.Id, FirstName = name, LastName = "Now", PreferredName = preferred,
            DateOfBirth = new DateOnly(2024, 9, 1), StartDate = starts, CreatedAtUtc = Now,
        };
        // Seven are in, one is absent, one comes after lunch on Tuesdays, one is at school until 3:15, one starts tomorrow, and one has no room yet.
        var foxesIn = Enumerable.Range(1, 7).Select(i => Child(calgary, foxes, $"Two{i}")).ToList();
        foxesIn[0].PreferredName = "Teddy";
        var (absent, later, atSchool, tomorrow, noRoom, bee) = (
            Child(calgary, foxes, "Abby"), Child(calgary, owls, "Lina"), Child(calgary, owls, "Omar"), Child(calgary, foxes, "Tom", starts: new DateOnly(2027, 1, 13)), Child(calgary, null, "Nia"),
            Child(toronto, bees, "Bea"));
        ChildSchedule Tuesdays(Child child, (TimeOnly, TimeOnly) visit, (TimeOnly, TimeOnly)? secondVisit = null)
        {
            var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = id, ChildId = child.Id, StartsOn = new DateOnly(2027, 1, 4), RecordedAtUtc = Now, RecordedByName = "Demo Director" };
            week.Set(DayOfWeek.Tuesday, visit);
            week.SetSecondVisit(DayOfWeek.Tuesday, secondVisit);
            return week;
        }
        StaffMember Staff(string name, StaffKind kind) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, FullName = name, Kind = kind, CreatedAtUtc = Now,
        };
        var (hannah, tolu, jordan, cook) = (Staff("Hannah Weiss", StaffKind.Employee), Staff("Tolu Bello", StaffKind.Employee), Staff("Jordan Lee", StaffKind.Employee), Staff("Remy Cook", StaffKind.Other));
        AttendanceEvent Event(AttendanceKind kind, DateTimeOffset at, Guid? child = null, Guid? staff = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, Kind = kind, ChildId = child, StaffMemberId = staff,
            RoomId = kind == AttendanceKind.ChildAbsent ? null : foxes.Id, OccurredAtUtc = at, ReceivedAtUtc = at,
        };
        ReportEntry Entry(string text, DateTimeOffset at, Guid? replaces = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, ChildId = foxesIn[1].Id, Kind = ReportEntryKind.Note, Text = text,
            OccurredAtUtc = at, ReceivedAtUtc = at, ReplacesEntryId = replaces,
        };
        TimePunch ClockedIn(StaffMember who, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, StaffMemberId = who.Id, Kind = TimePunchKind.ClockIn, AtUtc = at, RecordedByName = who.FullName,
        };
        var thread = new MessageThread { Id = Guid.NewGuid(), OrganisationId = id, CentreId = calgary.Id, ChildId = foxesIn[0].Id, CreatedAtUtc = Now, CentreReadAtUtc = At(8) };
        Message From(bool family, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = id, ThreadId = thread.Id, FromFamily = family, SenderName = "Someone", Text = "Hello", SentAtUtc = at,
        };

        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            system.Add(new Organisation { Id = id, Name = "Now Child Care", CreatedAtUtc = Now });
            await system.SaveChangesAsync();
        }
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(id));
        db.AddRange(calgary, toronto, foxes, owls, bees, absent, later, atSchool, tomorrow, noRoom, bee, hannah, tolu, jordan, cook);
        db.AddRange(foxesIn);
        db.AddRange(Tuesdays(later, (new(13, 0), new(17, 0))), Tuesdays(atSchool, (new(7, 15), new(8, 30)), (new(15, 15), new(17, 30))));
        var leftForSchool = Event(AttendanceKind.ChildCheckedOut, At(8, 21), child: atSchool.Id);
        (leftForSchool.RoomId, leftForSchool.LeftFor) = (null, LeavingFor.School);
        db.AddRange(Event(AttendanceKind.ChildCheckedIn, At(7, 20), child: atSchool.Id), leftForSchool);
        db.Add(Event(AttendanceKind.StaffSignedIn, At(8), staff: hannah.Id));
        db.AddRange(foxesIn.Select((c, i) => Event(AttendanceKind.ChildCheckedIn, At(8, 30 + i), child: c.Id)));
        db.AddRange(Event(AttendanceKind.ChildAbsent, At(9), child: absent.Id), Event(AttendanceKind.ChildCheckedIn, At(9, day: 11), child: noRoom.Id));
        var first = Entry("Sang", At(9));
        db.AddRange(first, Entry("Painted", At(9, 5)), Entry("Yesterday's", At(9, day: 11)));
        db.Add(Entry("Sang loudly", At(9, 10), first.Id));
        // Jordan forgot to clock out yesterday; the cook never signs in to a room.
        db.AddRange(ClockedIn(hannah, At(7, 55)), ClockedIn(tolu, At(9, 30)), ClockedIn(jordan, At(7, day: 11)), ClockedIn(cook, At(7)));
        db.Add(thread);
        db.AddRange(From(family: true, At(7)), From(family: true, At(8, 30)), From(family: true, At(9)), From(family: false, At(9, 30)));
        await db.SaveChangesAsync();
        return new Place(id, calgary.Id, toronto.Id, foxesIn[0].Id);
    }

    private CentreTodayService For(ClaimsPrincipal user)
    {
        var (database, person, time) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new FixedTime(Now));
        return new CentreTodayService(database, person, time, new AttendanceService(database, person, time), new ReportService(database, person, time));
    }

    [Fact]
    public async Task TheOwner_SeesEachCentresDayUpToNow()
    {
        var place = await SavedAsync();
        var owner = For(SignedInDatabase.Person(place.OrganisationId, Role.Owner, centreId: null));

        Assert.Equal(["Lakeside", "Prairie"], (await owner.CentresAsync()).Select(c => c.Name));

        var calgary = await owner.LoadAsync(place.Calgary);
        Assert.NotNull(calgary);
        Assert.Equal(("Prairie", "America/Edmonton", Now), (calgary.Name, calgary.Zone.Id, calgary.AsOfUtc));
        Assert.Equal(("7 of 10 children in", "1 due later, 1 left for school, 1 absent"), (calgary.InText, calgary.OthersText));
        Assert.Equal([("Foxes", "Over ratio"), ("Owls", "Nobody here now")], calgary.Rooms.Select(r => (r.Name, r.State)));
        Assert.Equal("Foxes needs 2 staff for 7 children; 1 signed in. Alta. Reg. 143/2008, Schedule 1, s. 27(1).", Assert.Single(calgary.Rooms[0].Verdict.Findings, f => f.IsBreach).Text);
        Assert.Equal("Hannah Weiss", Assert.Single(calgary.Rooms[0].Staff).Name);
        Assert.Equal(["Teddy Now", "Two2 Now", "Two3 Now", "Two4 Now", "Two5 Now", "Two6 Now", "Two7 Now"], calgary.Rooms[0].Here.Select(c => c.Name));
        Assert.Equal(["Abby Now"], calgary.Rooms[0].Others.Select(c => c.Name));
        Assert.Equal(("Lina Now", Whereabouts.DueLater, new TimeOnly(13, 0)), (calgary.Rooms[1].Others[0].Name, calgary.Rooms[1].Others[0].Where, calgary.Rooms[1].Others[0].DueAt));
        Assert.Equal(("Omar Now", "Left for school at 8:21 AM, usually back at 3:15 PM"), (calgary.Rooms[1].Others[1].Name, calgary.StatusOf(calgary.Rooms[1].Others[1], calgary.Rooms[1])));
        // Two adults from seven children (Schedule 1, s. 28(1)): only Hannah is in a room.
        Assert.Contains(calgary.CentreFindings, f => f.Rule == "R6");
        Assert.Equal(["Tolu Bello"], calgary.NotInARoom.Select(s => s.FullName));
        Assert.Equal("Abby Now marked absent", calgary.Latest[0].Text);
        Assert.Equal(2, calgary.ReportEntries);
        Assert.Equal((place.FirstChild, "Teddy Now", 2), (Assert.Single(calgary.Unread).ChildId, calgary.Unread[0].ChildName, calgary.Unread[0].Count));

        var toronto = await owner.LoadAsync(place.Toronto);
        Assert.NotNull(toronto);
        Assert.Equal(("0 of 1 children in", "1 not here yet", "Its room is within ratio"), (toronto.InText, toronto.OthersText, toronto.RoomsText));
        Assert.Empty(toronto.CentreFindings);
        Assert.Empty(toronto.Latest);
        Assert.Equal((0, 0), (toronto.ReportEntries, toronto.Unread.Count));
    }

    [Fact]
    public async Task ADirector_SeesTheirOwnCentre_AndNobodyElseSeesAny()
    {
        var place = await SavedAsync();

        var director = For(SignedInDatabase.Person(place.OrganisationId, Role.Director, place.Toronto));
        Assert.Equal(["Lakeside"], (await director.CentresAsync()).Select(c => c.Name));
        Assert.NotNull(await director.LoadAsync(place.Toronto));
        Assert.Null(await director.LoadAsync(place.Calgary));

        foreach (var (role, centre) in new (Role, Guid?)[] { (Role.Educator, place.Calgary), (Role.BillingAdmin, null), (Role.Parent, place.Calgary) })
        {
            var other = For(SignedInDatabase.Person(place.OrganisationId, role, centre));
            Assert.Empty(await other.CentresAsync());
            Assert.Null(await other.LoadAsync(place.Calgary));
        }

        // An owner may manage every centre of their organisation, and no centre of another one.
        var stranger = await SavedAsync();
        var elsewhere = For(SignedInDatabase.Person(stranger.OrganisationId, Role.Owner, centreId: null));
        Assert.Null(await elsewhere.LoadAsync(place.Calgary));
        Assert.Equal(new[] { stranger.Calgary, stranger.Toronto }.Order(), (await elsewhere.CentresAsync()).Select(c => c.Id).Order());
    }
}
