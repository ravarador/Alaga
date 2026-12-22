using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 11, against SQL Server: a Calgary centre's claim for November 2026, read from its
/// check-ins and time clock; the wages and hours its director adds; and what was recorded as sent. Only
/// the centre's owner and director see it, and the database keeps every row as it was recorded.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MonthlyClaimDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");

    private static readonly DateOnly November = new(2026, 11, 1);

    // A Monday.
    private static readonly DateOnly Nov2 = new(2026, 11, 2);

    private static readonly DateOnly Dec10 = new(2026, 12, 10);

    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Calgary);

    /// <summary>A clock the test sets, at noon in Calgary on December 10.</summary>
    private sealed class SettableTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = At(Dec10, 12);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>An organisation with two centres in Alberta and one in Ontario, and a room in each of the first two.</summary>
    private sealed record Place(Organisation Organisation, Centre Main, Centre West, Centre Toronto, Room Foxes, Room Club, Room Owls)
    {
        public Child Child(string first, string last, Room? room, DateOnly? starts = null, string? goesBy = null, Centre? centre = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, CentreId = (centre ?? Main).Id, RoomId = room?.Id, FirstName = first, LastName = last,
            PreferredName = goesBy, DateOfBirth = new(2024, 5, 1), StartDate = starts ?? new DateOnly(2026, 1, 5), CreatedAtUtc = At(new(2026, 1, 5), 9),
        };

        public StaffMember Staff(string name, StaffKind kind, StaffQualification qualification) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, CentreId = Main.Id, FullName = name, Kind = kind, Qualification = qualification,
            QualificationReference = qualification == StaffQualification.None ? null : "AB-1042", StartDate = new(2025, 1, 6), CreatedAtUtc = At(new(2026, 1, 5), 9),
        };

        public AttendanceEvent Event(AttendanceKind kind, DateTimeOffset at, Child? child = null, StaffMember? staff = null, Room? room = null, Guid? undoes = null, Centre? centre = null) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, CentreId = (centre ?? Main).Id, Kind = kind, ChildId = child?.Id, StaffMemberId = staff?.Id,
            RoomId = room?.Id, UndoesEventId = undoes, OccurredAtUtc = at, ReceivedAtUtc = at,
        };

        public IEnumerable<AttendanceEvent> Came(Child child, DateOnly day, int from, int to, Centre? centre = null, Room? room = null) =>
        [
            Event(AttendanceKind.ChildCheckedIn, At(day, from), child, room: room ?? Foxes, centre: centre),
            Event(AttendanceKind.ChildCheckedOut, At(day, to), child, centre: centre),
        ];

        public TimePunch Punch(StaffMember staff, TimePunchKind kind, DateTimeOffset at) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = Organisation.Id, CentreId = Main.Id, StaffMemberId = staff.Id, Kind = kind, AtUtc = at, RecordedByName = staff.FullName,
        };
    }

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = At(new(2026, 1, 5), 9);
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        Centre CentreAt(string part, string province, string zone) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} {part}", Province = province, TimeZoneId = zone,
            OpensAt = new(7, 0), ClosesAt = new(18, 0), CreatedAtUtc = now,
        };
        Room RoomAt(Centre centre, string called, AgeGroup group) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = called, AgeGroup = group, LicensedCapacity = 12, CreatedAtUtc = now,
        };
        var (main, west) = (CentreAt("main", Provinces.Alberta, Calgary.Id), CentreAt("west", Provinces.Alberta, Calgary.Id));
        var place = new Place(organisation, main, west, CentreAt("Toronto", Provinces.Ontario, "America/Toronto"),
            RoomAt(main, "Foxes", AgeGroup.DayCare19MonthsTo2Years), RoomAt(main, "Club", AgeGroup.OutOfSchoolCare), RoomAt(west, "Owls", AgeGroup.DayCare19MonthsTo2Years));
        await SaveAsync(organisation, place.Main, place.West, place.Toronto, place.Foxes, place.Club, place.Owls);
        return place;
    }

    private async Task SaveAsync(params object[] rows)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private ClaimService Claims(ClaimsPrincipal user, TimeProvider time)
    {
        var (database, current) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
        return new ClaimService(database, current, new TimesheetService(database, current, time), time);
    }

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.Main.Id, "Dana Director");

    private static ClaimsPrincipal Owner(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Owner, null, "Olive Owner");

    [Fact]
    public async Task TheMonth_IsReadFromTheCheckInsAndTheClock_ForWhoeverWasThere()
    {
        var place = await SavedPlaceAsync("Claim month");
        var (maya, zoe) = (place.Child("Mayumi", "Ito", place.Foxes, goesBy: "Maya"), place.Child("Zoe", "Marsh", place.Club));
        // Leo moved west on November 16, and Ida came the other way in December. Omar has no room yet, and Uma starts in December.
        var leo = place.Child("Leo", "Tran", place.Owls, centre: place.West);
        var ida = place.Child("Ida", "Novak", place.Foxes);
        var (omar, uma) = (place.Child("Omar", "Farah", null), place.Child("Uma", "Shah", place.Foxes, starts: new(2026, 12, 1)));
        ChildMove Moved(Child child, Centre from, Centre to, Room room, DateOnly on) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = child.Id, FromCentreId = from.Id, ToCentreId = to.Id, ToRoomId = room.Id,
            MovesOn = on, RecordedAtUtc = At(Nov2, 9), RecordedByName = "Olive Owner", MovedAtUtc = At(on, 0),
        };
        var grace = place.Staff("Grace Mensah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2);
        var priya = place.Staff("Priya Nair", StaffKind.Supervisor, StaffQualification.EarlyChildhoodEducatorLevel3);
        var sophie = place.Staff("Sophie Lam", StaffKind.Employee, StaffQualification.None);
        var carl = place.Staff("Carl Cook", StaffKind.Other, StaffQualification.EarlyChildhoodEducatorLevel1);
        var elena = place.Staff("Elena Popov", StaffKind.Other, StaffQualification.None);
        var mistake = place.Event(AttendanceKind.ChildCheckedIn, At(Nov2.AddDays(3), 8), maya, room: place.Foxes);
        var week = new ChildSchedule { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ChildId = maya.Id, StartsOn = new(2026, 1, 5), RecordedAtUtc = At(Nov2, 9), RecordedByName = "Olive Owner" };
        (week.MondayArrives, week.MondayLeaves, week.TuesdayArrives, week.TuesdayLeaves) = (new(8, 0), new(16, 0), new(8, 0), new(16, 0));
        await SaveAsync(
        [
            maya, zoe, leo, ida, omar, uma, grace, priya, sophie, carl, elena, week,
            Moved(leo, place.Main, place.West, place.Owls, new(2026, 11, 16)), Moved(ida, place.West, place.Main, place.Foxes, new(2026, 12, 1)),
            new StaffCredential
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = grace.Id, Kind = StaffCredentialKind.EceCertificate, IssuedOn = new(2024, 5, 1),
                RecordedAtUtc = At(Nov2, 9), RecordedByName = "Olive Owner",
            },
            // The day before the month and the day after it aren't counted. On the 3rd nobody checked Maya out.
            .. place.Came(maya, new(2026, 10, 30), 8, 16), .. place.Came(maya, new(2026, 12, 1), 8, 16), .. place.Came(maya, Nov2, 8, 16),
            place.Event(AttendanceKind.ChildCheckedIn, At(Nov2.AddDays(1), 8), maya, room: place.Foxes),
            place.Event(AttendanceKind.ChildAbsent, At(Nov2.AddDays(2), 9), maya),
            // Checked in by mistake on the 5th, and taken back in December.
            mistake, place.Event(AttendanceKind.Undone, At(new(2026, 12, 2), 9), undoes: mistake.Id),
            .. place.Came(zoe, Nov2, 15, 17, room: place.Club),
            .. place.Came(leo, Nov2, 8, 12), .. place.Came(leo, new(2026, 11, 17), 8, 13, place.West, place.Owls), .. place.Came(ida, new(2026, 11, 17), 8, 14, place.West, place.Owls),
            // The same Monday: Grace in Foxes all day with a break, Priya in Foxes for an hour, and Sophie, who isn't certified.
            place.Punch(grace, TimePunchKind.ClockIn, At(Nov2, 7)), place.Punch(grace, TimePunchKind.BreakStart, At(Nov2, 12)),
            place.Punch(grace, TimePunchKind.BreakEnd, At(Nov2, 12, 30)), place.Punch(grace, TimePunchKind.ClockOut, At(Nov2, 15)),
            place.Event(AttendanceKind.StaffSignedIn, At(Nov2, 7), staff: grace, room: place.Foxes), place.Event(AttendanceKind.StaffSignedOut, At(Nov2, 15), staff: grace),
            place.Punch(priya, TimePunchKind.ClockIn, At(Nov2, 9)), place.Punch(priya, TimePunchKind.ClockOut, At(Nov2, 17)),
            place.Event(AttendanceKind.StaffSignedIn, At(Nov2, 9), staff: priya, room: place.Foxes), place.Event(AttendanceKind.StaffSignedOut, At(Nov2, 10), staff: priya),
            place.Punch(sophie, TimePunchKind.ClockIn, At(Nov2, 9)), place.Punch(sophie, TimePunchKind.ClockOut, At(Nov2, 17)),
            new TimeOffRequest
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, StaffMemberId = priya.Id, FirstDay = new(2026, 11, 16), LastDay = new(2026, 11, 20),
                RequestedAtUtc = At(Nov2, 9), RequestedByName = "Priya Nair", State = TimeOffState.Approved, DecidedAtUtc = At(Nov2, 10), DecidedByName = "Olive Owner",
            },
        ]);

        var clock = new SettableTime();
        var director = Claims(Director(place), clock);
        Assert.Equal([(place.Main.Id, "Claim month main")], (await director.CentresAsync()).Select(c => (c.Id, c.Name)));
        Assert.Equal(Dec10, await director.TodayAsync(place.Main.Id));
        // Any day of the month will do.
        var sheet = (await director.SheetAsync(place.Main.Id, new(2026, 11, 19)))!;
        Assert.Equal((November, Dec10, true, true, false), (sheet.Month, sheet.Today, sheet.IsOver, sheet.HasOpeningHours, sheet.RemindersOff));

        Assert.Equal(
            [("Leo Tran", null, CareProgram.DayCare, 240, 1), ("Mayumi Ito", "Maya", CareProgram.DayCare, 480, 1), ("Zoe Marsh", null, CareProgram.OutOfSchoolCare, 120, 1)],
            sheet.Children.Select(c => (c.Name, c.GoesBy, c.Program!.Value, c.AttendedMinutes, c.DaysAttended)));
        var line = sheet.Children.Single(c => c.Id == maya.Id);
        Assert.Equal([(Nov2, 480), (Nov2.AddDays(1), 0), (Nov2.AddDays(2), 0)], line.Days.Select(d => (d.Day, d.Minutes)));
        // Mondays and Tuesdays: five and four in November.
        Assert.Equal(9 * 480, line.UsualMinutes);

        Assert.Equal([("Grace Mensah", 450, 0), ("Priya Nair", 60, 420)], sheet.Educators.Select(e => (e.Name, e.ChildcareMinutes, e.AdministrativeMinutes)));
        Assert.Equal([(2, "AB-1042"), (3, "AB-1042")], sheet.Educators.Select(e => (e.Level!.Value, e.Certificate)));
        Assert.Equal(["Carl Cook", "Sophie Lam"], sheet.NotOnClaim.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Empty(sheet.Sent);

        // In the west Leo is there from the 16th, and Ida until November's end.
        var west = (await Claims(Owner(place), clock).SheetAsync(place.West.Id, November))!;
        Assert.Equal([("Ida Novak", 360), ("Leo Tran", 300)], west.Children.Select(c => (c.Name, c.AttendedMinutes)));
        Assert.Empty(west.Educators);
        // A month that hasn't begun has no claim.
        Assert.Null(await director.SheetAsync(place.Main.Id, new(2027, 1, 1)));
    }

    [Fact]
    public async Task WagesAndHoursByHand_GoOnTheClaim_AndWhatWasSentIsKept()
    {
        var place = await SavedPlaceAsync("Claim sent");
        var maya = place.Child("Maya", "Ito", place.Foxes);
        var grace = place.Staff("Grace Mensah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2);
        var volunteer = place.Staff("Vera Vale", StaffKind.StudentOrVolunteer, StaffQualification.None);
        await SaveAsync(
        [
            maya, grace, volunteer, .. place.Came(maya, Nov2, 8, 16), .. place.Came(maya, new(2026, 12, 1), 8, 16),
            place.Punch(grace, TimePunchKind.ClockIn, At(Nov2, 8)), place.Punch(grace, TimePunchKind.ClockOut, At(Nov2, 16)),
        ]);
        var clock = new SettableTime();
        var director = Claims(Director(place), clock);
        async Task<ClaimEducator> GraceAsync() => Assert.Single((await director.SheetAsync(place.Main.Id, November))!.Educators);
        async Task<ClaimChild> MayaAsync() => Assert.Single((await director.SheetAsync(place.Main.Id, November))!.Children);

        // A wage from a day; one recorded later for the same day corrects it, and a raise leaves the month before alone.
        Assert.Equal(["Enter the hourly wage."], await director.RecordWageAsync(place.Main.Id, grace.Id, new(null, November, false)));
        Assert.Empty(await director.RecordWageAsync(place.Main.Id, grace.Id, new(12.50m, new(2025, 1, 6), false)));
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Empty(await director.RecordWageAsync(place.Main.Id, grace.Id, new(21.50m, new(2025, 1, 6), false)));
        Assert.Empty(await director.RecordWageAsync(place.Main.Id, grace.Id, new(23m, new(2026, 12, 1), true)));
        var educator = await GraceAsync();
        Assert.Equal((21.50m, false, "Dana Director", 3), (educator.Wage!.HourlyRate, educator.Wage.IsSalaried, educator.Wage.RecordedByName, educator.Wages.Count));

        // Hours by hand: a staff meeting, vacation only once on a salary and at most 120 hours a year, and a child's missed check-out.
        Assert.Empty(await director.AddHoursAsync(place.Main.Id, November, grace.Id, new(ClaimHoursKind.Childcare, 1.5m, " Staff meeting ")));
        Assert.Equal(["Administrative hours can be claimed only for the program supervisor."],
            await director.AddHoursAsync(place.Main.Id, November, grace.Id, new(ClaimHoursKind.Administrative, 2, "Office")));
        Assert.Equal(["Vacation hours can be claimed only for someone on a salary. Record that with their wage first."],
            await director.AddHoursAsync(place.Main.Id, November, grace.Id, new(ClaimHoursKind.Vacation, 40, "Vacation")));
        var december = new DateOnly(2026, 12, 1);
        Assert.Empty(await director.AddHoursAsync(place.Main.Id, december, grace.Id, new(ClaimHoursKind.Vacation, 100, "Vacation")));
        Assert.Equal(["Only 120 vacation hours a year can be claimed, and 100.00 h of 2026 are on a claim already."],
            await director.AddHoursAsync(place.Main.Id, december, grace.Id, new(ClaimHoursKind.Vacation, 40, "Vacation")));
        Assert.Equal(["Not a paid employee."], await director.AddHoursAsync(place.Main.Id, November, volunteer.Id, new(ClaimHoursKind.Childcare, 1, "Helped")));
        Assert.Equal(["That month hasn't begun yet."], await director.AddHoursAsync(place.Main.Id, new(2027, 1, 1), grace.Id, new(ClaimHoursKind.Childcare, 1, "Early")));
        Assert.Empty(await director.AddHoursAsync(place.Main.Id, November, maya.Id, new(ClaimHoursKind.Attendance, 7.75m, "Left at 3:45")));
        Assert.Equal((570, 0, 0), ((educator = await GraceAsync()).ChildcareMinutes, educator.AdministrativeMinutes, educator.VacationMinutes));
        Assert.Equal(("Staff meeting", "Dana Director"), (Assert.Single(educator.ByHand).Reason, educator.ByHand[0].RecordedByName));
        Assert.Equal(945, (await MayaAsync()).AttendedMinutes);
        Assert.Equal([ClaimService.PersonNotFound], await director.AddHoursAsync(place.Main.Id, November, Guid.NewGuid(), new(ClaimHoursKind.Attendance, 1, "Nobody")));

        // Taken back once.
        var meeting = educator.ByHand[0].Id;
        Assert.Empty(await director.TakeBackHoursAsync(place.Main.Id, meeting));
        Assert.Equal([ClaimService.EntryNotFound], await director.TakeBackHoursAsync(place.Main.Id, meeting));
        Assert.Equal(480, (await GraceAsync()).ChildcareMinutes);

        // The home page asks for November until it is sent, and for no month without a check-in. December isn't over.
        var reminder = Assert.Single(await director.RemindersAsync());
        Assert.Equal((place.Main.Id, "Claim sent main", November, "Send it by December 20, 2026 to keep the monthly advance."), (reminder.CentreId, reminder.CentreName, reminder.Month, reminder.Text));
        await director.SetRemindersAsync(place.Main.Id, off: true);
        Assert.Empty(await director.RemindersAsync());
        await director.SetRemindersAsync(place.Main.Id, off: false);
        Assert.Equal(["The portal takes this claim from January 1, 2027."], await director.MarkSentAsync(place.Main.Id, december, new(Dec10, null)));
        Assert.Empty(await director.MarkSentAsync(place.Main.Id, November, new(new(2026, 12, 4), " C-1042 ")));
        Assert.Empty(await director.RemindersAsync());

        var sheet = (await director.SheetAsync(place.Main.Id, November))!;
        var sent = Assert.Single(sheet.Sent);
        Assert.Equal((new DateOnly(2026, 12, 4), "C-1042", "Dana Director"), (sent.SentOn, sent.Reference, sent.RecordedByName));
        Assert.Equal([new SentChild(maya.Id, "Maya Ito", 945)], sent.Lines.Children);
        Assert.Equal([new SentEducator(grace.Id, "Grace Mensah", 480, 0, 0, 21.50m)], sent.Lines.Educators);
        Assert.Empty(MonthlyClaimRules.Changes(sent.Lines, sheet.Lines));

        // Something changes afterwards: it says what, until an adjustment is sent. Taken back, the first one stands again.
        Assert.Empty(await director.AddHoursAsync(place.Main.Id, November, maya.Id, new(ClaimHoursKind.Attendance, -0.75m, "Left at 3:00")));
        sheet = (await director.SheetAsync(place.Main.Id, November))!;
        Assert.Equal(["Maya Ito: hours attended were 15.75, now 15.00"], MonthlyClaimRules.Changes(sheet.Sent[0].Lines, sheet.Lines));
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Empty(await director.MarkSentAsync(place.Main.Id, November, new(Dec10, null)));
        sheet = (await director.SheetAsync(place.Main.Id, November))!;
        Assert.Equal([null, "C-1042"], sheet.Sent.Select(s => s.Reference));
        Assert.Empty(MonthlyClaimRules.Changes(sheet.Sent[0].Lines, sheet.Lines));
        Assert.Empty(await director.TakeBackSentAsync(place.Main.Id, sheet.Sent[0].Id));
        Assert.Equal([ClaimService.EntryNotFound], await director.TakeBackSentAsync(place.Main.Id, sheet.Sent[0].Id));
        Assert.Equal(["C-1042"], (await director.SheetAsync(place.Main.Id, November))!.Sent.Select(s => s.Reference));

        // The activity log says who did what, and never an amount.
        var log = new AuditLogReader(new SignedInDatabase(fixture, Director(place)), new CurrentUser { User = Director(place) });
        var lines = (await log.PageAsync(null)).Lines.Select(l => string.Join(" | ", l.Details.Prepend(l.Summary))).ToList();
        Assert.Contains("Hourly wage recorded: Grace Mensah | From: December 1, 2026", lines);
        Assert.Contains("Hours added to the claim by hand: Grace Mensah | Childcare hours: 1.50 h | For: November 2026 | Reason: Staff meeting", lines);
        Assert.Contains("Hours added by hand taken off the claim: Grace Mensah", lines);
        Assert.Contains("Hours added to the claim by hand: Maya Ito | Hours attended: -0.75 h | For: November 2026 | Reason: Left at 3:00", lines);
        Assert.Contains("Monthly claim marked as sent: November 2026 | Sent on: December 4, 2026 | Confirmation number: C-1042", lines);
        Assert.Contains("Monthly claim no longer marked as sent: November 2026", lines);
        Assert.Contains(lines, l => l.Contains("Monthly claim reminders", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Contains("21.5", StringComparison.Ordinal) || l.Contains("12.5", StringComparison.Ordinal) || l.Contains("23", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OnlyTheOwnerAndTheCentresDirector_OpenIt_AndOntariosCentresHaveNone()
    {
        var place = await SavedPlaceAsync("Claim guarded");
        var other = await SavedPlaceAsync("Claim elsewhere");
        var (maya, grace) = (place.Child("Maya", "Ito", place.Foxes), place.Staff("Grace Mensah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2));
        await SaveAsync([maya, grace, .. place.Came(maya, Nov2, 8, 16)]);
        var clock = new SettableTime();
        var director = Claims(Director(place), clock);
        Assert.Empty(await director.AddHoursAsync(place.Main.Id, November, maya.Id, new(ClaimHoursKind.Attendance, 1, "Missed")));
        Assert.Empty(await director.MarkSentAsync(place.Main.Id, November, new(Dec10, null)));
        var sheet = (await director.SheetAsync(place.Main.Id, November))!;
        var (hoursId, claimId) = (sheet.Children[0].ByHand[0].Id, sheet.Sent[0].Id);

        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.RegionalManager, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.BillingAdmin, null),
            SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var claims = Claims(user, clock);
            Assert.DoesNotContain(place.Main.Id, (await claims.CentresAsync()).Select(c => c.Id));
            Assert.Null(await claims.TodayAsync(place.Main.Id));
            Assert.Null(await claims.SheetAsync(place.Main.Id, November));
            Assert.Equal([ClaimService.CentreNotFound], await claims.RecordWageAsync(place.Main.Id, grace.Id, new(20m, November, false)));
            Assert.Equal([ClaimService.CentreNotFound], await claims.AddHoursAsync(place.Main.Id, November, maya.Id, new(ClaimHoursKind.Attendance, 1, "No")));
            Assert.Equal([ClaimService.EntryNotFound], await claims.TakeBackHoursAsync(place.Main.Id, hoursId));
            Assert.Equal([ClaimService.CentreNotFound], await claims.MarkSentAsync(place.Main.Id, November, new(Dec10, null)));
            Assert.Equal([ClaimService.EntryNotFound], await claims.TakeBackSentAsync(place.Main.Id, claimId));
            await claims.SetRemindersAsync(place.Main.Id, off: true);
            Assert.DoesNotContain(place.Main.Id, (await claims.RemindersAsync()).Select(r => r.CentreId));
        }
        Assert.False((await director.SheetAsync(place.Main.Id, November))!.RemindersOff);

        // The owner has both Alberta centres, and nobody has Ontario's. People and entries of one centre can't be reached through the other.
        var owner = Claims(Owner(place), clock);
        Assert.Equal([place.Main.Id, place.West.Id], (await owner.CentresAsync()).Select(c => c.Id));
        Assert.Null(await owner.SheetAsync(place.Toronto.Id, November));
        Assert.Equal([ClaimService.CentreNotFound], await owner.MarkSentAsync(place.Toronto.Id, November, new(Dec10, null)));
        Assert.Equal([ClaimService.PersonNotFound], await owner.RecordWageAsync(place.West.Id, grace.Id, new(20m, November, false)));
        Assert.Equal([ClaimService.PersonNotFound], await owner.AddHoursAsync(place.West.Id, November, maya.Id, new(ClaimHoursKind.Attendance, 1, "No")));
        Assert.Equal([ClaimService.EntryNotFound], await owner.TakeBackHoursAsync(place.West.Id, hoursId));
        Assert.Equal([ClaimService.EntryNotFound], await owner.TakeBackSentAsync(place.West.Id, claimId));
    }

    [Fact]
    public async Task TheDatabase_KeepsEachRowInItsOrganisation_AndAsItWasRecorded()
    {
        var place = await SavedPlaceAsync("Claim kept");
        var other = await SavedPlaceAsync("Claim outsider");
        var (maya, grace) = (place.Child("Maya", "Ito", place.Foxes), place.Staff("Grace Mensah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2));
        await SaveAsync(maya, grace);
        StaffWage Wage() => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = grace.Id, StartsOn = November, HourlyRate = 21.50m, RecordedAtUtc = At(Dec10, 9), RecordedByName = "Dana",
        };
        ClaimHours Hours() => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, Month = November, Kind = ClaimHoursKind.Attendance, ChildId = maya.Id,
            Minutes = 60, Reason = "Missed", RecordedAtUtc = At(Dec10, 9), RecordedByName = "Dana",
        };
        MonthlyClaim Claim() => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, Month = November, SentOn = Dec10, Lines = """{"Children":[],"Educators":[]}""",
            RecordedAtUtc = At(Dec10, 9), RecordedByName = "Dana",
        };
        var (wage, hours, claim) = (Wage(), Hours(), Claim());
        await SaveAsync(wage, hours, claim);

        // Another organisation finds none of them, whatever it asks for, and can't add to this one's.
        await using (var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id)))
        {
            Assert.Equal((0, 0, 0), (await outsider.StaffWages.CountAsync(), await outsider.ClaimHours.CountAsync(), await outsider.MonthlyClaims.CountAsync()));
            foreach (var table in new[] { "StaffWages", "ClaimHours", "MonthlyClaims" })
            {
                Assert.Equal(0, (await outsider.Database.SqlQueryRaw<int>($"SELECT COUNT(*) AS [Value] FROM [{table}]").ToListAsync()).Single());
            }
        }
        foreach (object row in new object[] { Wage(), Hours(), Claim() })
        {
            await using var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
            outsider.Add(row);
            await Assert.ThrowsAsync<TenantViolationException>(() => outsider.SaveChangesAsync());
        }

        // Nothing recorded can be changed or deleted; hours and a sent claim can be taken back, once.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task RefusedAsync(string sql, Guid id) => Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, id))).Number);
        await RefusedAsync("UPDATE StaffWages SET HourlyRate = 40 WHERE Id = {0}", wage.Id);
        await RefusedAsync("DELETE FROM StaffWages WHERE Id = {0}", wage.Id);
        foreach (var (table, column, id) in new[] { ("ClaimHours", "Reason", hours.Id), ("MonthlyClaims", "Lines", claim.Id) })
        {
            await RefusedAsync($"UPDATE {table} SET {column} = 'Changed' WHERE Id = {{0}}", id);
            await RefusedAsync($"UPDATE {table} SET {column} = 'Changed', TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Dana' WHERE Id = {{0}}", id);
            await RefusedAsync($"DELETE FROM {table} WHERE Id = {{0}}", id);
            Assert.Equal(1, await db.Database.ExecuteSqlRawAsync($"UPDATE {table} SET TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Dana' WHERE Id = {{0}}", id));
            await RefusedAsync($"UPDATE {table} SET TakenBackAtUtc = NULL, TakenBackByName = NULL WHERE Id = {{0}}", id);
            await RefusedAsync($"DELETE FROM {table} WHERE Id = {{0}}", id);
        }
    }

    [Fact]
    public async Task TheDatabase_RefusesRowsThatMakeNoSense()
    {
        var place = await SavedPlaceAsync("Claim sense");
        var (maya, grace) = (place.Child("Maya", "Ito", place.Foxes), place.Staff("Grace Mensah", StaffKind.Employee, StaffQualification.EarlyChildhoodEducatorLevel2));
        await SaveAsync(maya, grace);
        ClaimHours Hours(Action<ClaimHours> change)
        {
            var row = new ClaimHours
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, Month = November, Kind = ClaimHoursKind.Childcare, StaffMemberId = grace.Id,
                Minutes = 60, Reason = "Meeting", RecordedAtUtc = At(Dec10, 9), RecordedByName = "Dana",
            };
            change(row);
            return row;
        }
        MonthlyClaim Claim(DateOnly month, DateOnly sentOn) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, Month = month, SentOn = sentOn, Lines = "{}", RecordedAtUtc = At(Dec10, 9), RecordedByName = "Dana",
        };
        StaffWage Wage(decimal rate) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, StaffMemberId = grace.Id, StartsOn = November, HourlyRate = rate, RecordedAtUtc = At(Dec10, 9), RecordedByName = "Dana",
        };
        foreach (object row in new object[]
        {
            Wage(0m), Wage(201m),
            // Not the first of a month; no hours; more than a month has; for nobody; for both; a child's hours for an educator.
            Hours(h => h.Month = Nov2), Hours(h => h.Minutes = 0), Hours(h => h.Minutes = ClaimHours.MaxMinutes + 1), Hours(h => h.StaffMemberId = null), Hours(h => h.ChildId = maya.Id),
            Hours(h => h.Kind = ClaimHoursKind.Attendance),
            // Not the first of a month, and sent before the month was over.
            Claim(Nov2, Dec10), Claim(November, new(2026, 11, 30)),
        })
        {
            await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
            db.Add(row);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            // 547: a check constraint.
            Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
        }
    }
}
