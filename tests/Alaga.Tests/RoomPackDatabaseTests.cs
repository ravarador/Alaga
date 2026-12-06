using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Schedule;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 3.6, task 3: a room's records pack against SQL Server. A month of Busy Bees holds every
/// day, and on the day Maya was there her check-in and check-out, Grace signing in, her daily report
/// with the nap and sleep check (a removed entry left out), her incident, the medication she was
/// given and her observation; Leo, in another room, isn't in it. The PDF says the same. Only the
/// centre's managers get a pack, of a month or less.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class RoomPackDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly DateOnly Day = new(2026, 11, 18);

    // Sunday, December 6, 2026, 10:00 AM in Toronto.
    private static readonly DateTimeOffset Now = At(new DateOnly(2026, 12, 6), 10, 0);

    private static DateTimeOffset At(DateOnly day, int hour, int minute) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Toronto);

    private static DateTimeOffset At(int hour, int minute = 0) => At(Day, hour, minute);

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room BusyBees, Room Explorers, Child Maya, Child Leo, StaffMember Grace);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now, TimeZoneId = "America/Toronto" };
        Room Room(string roomName, AgeGroup ageGroup) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = roomName, AgeGroup = ageGroup,
            LicensedCapacity = 10, SleepCheckMinutes = 15, CreatedAtUtc = now,
        };
        var bees = Room("Busy Bees", AgeGroup.Toddler);
        var explorers = Room("Little Explorers", AgeGroup.Preschool);
        Child Child(string first, string last, Room room) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Lee",
            Kind = StaffKind.Employee, Qualification = StaffQualification.None, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, bees, explorers, Child("Maya", "Santos", bees), Child("Leo", "Okafor", explorers), grace);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, bees, explorers, place.Maya, place.Leo, grace);
        await db.SaveChangesAsync();
        return place;
    }

    private RoomPackService Packs(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SettableTime(Now));

    [Fact]
    public async Task AMonthOfARoom_HoldsEachDay_AndTheRecordsOfWhoWasInIt()
    {
        var place = await SavedPlaceAsync("Room pack");
        var org = place.Organisation.Id;
        var centre = place.Centre.Id;
        AttendanceEvent Event(AttendanceKind kind, DateTimeOffset at, Guid? child = null, Guid? member = null, Guid? room = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, Kind = kind, ChildId = child, StaffMemberId = member, RoomId = room,
            OccurredAtUtc = at, ReceivedAtUtc = at,
        };
        ReportEntry Entry(Child child, ReportEntryKind kind, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, ChildId = child.Id, Kind = kind, OccurredAtUtc = at, ReceivedAtUtc = at,
        };
        var nap = Entry(place.Maya, ReportEntryKind.Nap, At(14));
        nap.StartedAtUtc = At(13);
        nap.EndedAtUtc = At(14);
        var check = Entry(place.Maya, ReportEntryKind.SleepCheck, At(13, 15));
        check.Position = SleepPosition.Back;
        var mistaken = Entry(place.Maya, ReportEntryKind.Note, At(15));
        mistaken.Text = "Wrong child.";
        var removal = Entry(place.Maya, ReportEntryKind.Removed, At(15, 5));
        removal.ReplacesEntryId = mistaken.Id;
        var leosNote = Entry(place.Leo, ReportEntryKind.Note, At(10));
        leosNote.Text = "Leo painted.";
        var authorization = new MedicationAuthorization
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, ChildId = place.Maya.Id, Medication = "Children's Tylenol", Amount = "5 mL",
            Times = "Every 6 hours", StartsOn = Day, EndsOn = Day.AddDays(2), AuthorizedAtUtc = At(7), AuthorizedByName = "Ana Santos",
        };
        var observation = new Observation
        {
            Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, ObservedOn = Day, Text = "Built a tower of six blocks.",
            Foundations = LearningFoundation.Engagement, RecordedAtUtc = At(11), RecordedByName = "Grace Lee",
        };
        observation.Children.Add(new ObservationChild { Id = Guid.NewGuid(), OrganisationId = org, ObservationId = observation.Id, ChildId = place.Maya.Id });
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.AddRange(
                Event(AttendanceKind.StaffSignedIn, At(7, 30), member: place.Grace.Id, room: place.BusyBees.Id),
                Event(AttendanceKind.ChildCheckedIn, At(8), place.Maya.Id, room: place.BusyBees.Id),
                Event(AttendanceKind.ChildCheckedIn, At(8, 10), place.Leo.Id, room: place.Explorers.Id),
                Event(AttendanceKind.ChildCheckedOut, At(16, 30), place.Maya.Id),
                Event(AttendanceKind.StaffSignedOut, At(17), member: place.Grace.Id),
                nap, check, mistaken, leosNote, authorization, observation,
                new Incident
                {
                    Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, ChildId = place.Maya.Id, OccurredAtUtc = At(10, 30),
                    Location = "Playground", WhatHappened = "Tripped on the step.", Injury = "Scraped knee", FirstAid = "Washed and bandaged",
                    RecordedAtUtc = At(10, 35), RecordedByName = "Grace Lee",
                },
                new MedicationDose
                {
                    Id = Guid.NewGuid(), OrganisationId = org, CentreId = centre, ChildId = place.Maya.Id, AuthorizationId = authorization.Id,
                    GivenAtUtc = At(11, 0), RecordedAtUtc = At(11, 1), RecordedByName = "Grace Lee",
                });
            await db.SaveChangesAsync();
            db.Add(removal);
            await db.SaveChangesAsync();
        }

        var director = SignedInDatabase.Person(org, Role.Director, centre, "Dana Director");
        var packs = Packs(director);
        Assert.Equal([new PackRoom(place.BusyBees.Id, "Busy Bees"), new PackRoom(place.Explorers.Id, "Little Explorers")], await packs.RoomsAsync(centre));

        var (from, to) = RoomPackRules.Month(Day, new DateOnly(2026, 12, 6));
        var pack = (await packs.PackAsync(place.BusyBees.Id, from, to))!;
        Assert.Equal(("Busy Bees", place.Centre.Name, 30), (pack.RoomName, pack.CentreName, pack.Days.Count));
        Assert.Equal(29, pack.Days.Count(d => d.IsEmpty));
        var day = pack.Days.Single(d => d.Day == Day);
        Assert.Equal(["8:00 AM: Maya Santos checked in.", "4:30 PM: Maya Santos checked out."], day.Attendance);
        Assert.Equal(["7:30 AM: Grace Lee signed in.", "5:00 PM: Grace Lee signed out."], day.Staff);
        var report = Assert.Single(day.Reports);
        Assert.Equal("Maya Santos", report.ChildName);
        Assert.Equal(["1:00 PM Napped 1:00 PM to 2:00 PM (1 h).", "1:15 PM Sleep check: on their back."], report.Entries);
        Assert.Equal(["10:30 AM: Maya Santos, Playground. Tripped on the step. Injury: Scraped knee. First aid: Washed and bandaged. Not signed by the family. Logged by Grace Lee."],
            day.Incidents);
        Assert.Equal(["11:00 AM: Maya Santos, Children's Tylenol, 5 mL; given by Grace Lee."], day.Medication);
        Assert.Equal(["Maya Santos: Built a tower of six blocks. (Engagement; by Grace Lee)"], day.Observations);

        var pdf = (await packs.PdfAsync(place.BusyBees.Id, from, to))!;
        Assert.Equal("busy-bees-records-2026-11-01-to-2026-11-30.pdf", pdf.FileName);
        using var document = PdfDocument.Open(pdf.Content);
        var text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
        foreach (var expected in new[] { "Busy Bees: records, November 1, 2026 to November 30, 2026", "Wednesday, November 18, 2026", "Sunday, November 1, 2026", "Sleep check: on their back.", "Children's Tylenol" })
        {
            Assert.Contains(expected, text);
        }
        Assert.DoesNotContain("Leo", text);
        Assert.DoesNotContain("Wrong child", text);

        // Longer than 31 days, or ending after today: no pack.
        Assert.Null(await packs.PackAsync(place.BusyBees.Id, new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1)));
        Assert.Null(await packs.PackAsync(place.BusyBees.Id, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 7)));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_GetAPack()
    {
        var place = await SavedPlaceAsync("Room pack guarded");
        var other = await SavedPlaceAsync("Room pack elsewhere");
        Assert.NotNull(await Packs(SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null)).PackAsync(place.BusyBees.Id, Day, Day));
        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Parent, null),
            SignedInDatabase.Person(other.Organisation.Id, Role.Director, other.Centre.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var packs = Packs(user);
            Assert.Null(await packs.PackAsync(place.BusyBees.Id, Day, Day));
            Assert.Null(await packs.PdfAsync(place.BusyBees.Id, Day, Day));
            Assert.Empty(await packs.RoomsAsync(place.Centre.Id));
        }
    }
}
