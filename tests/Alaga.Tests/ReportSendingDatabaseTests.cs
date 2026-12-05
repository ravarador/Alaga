using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Alaga.Web.Reports;
using Alaga.Web.Setup;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.3, task 4: daily reports sent to families, against SQL Server. A report goes to the
/// guardians who may see the child's records, by email and on their page; a guardian under a
/// "may not pick up" restriction gets nothing; an empty report isn't sent; the scheduled send goes
/// at the centre's local send time and only once a day. The tests use a day in the past, so the
/// web app's own scheduled send, which only sends today's reports, never touches them.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class ReportSendingDatabaseTests(AspireAppFixture fixture)
{
    /// <summary>A Wednesday in Toronto: 9:00 local is 14:00 UTC.</summary>
    private static readonly DateOnly Day = new(2026, 11, 18);

    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 18, hour + 5, minute, 0, TimeSpan.Zero);

    private sealed record Place(
        Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, Child Aria,
        AlagaUser MayasMother, AlagaUser MayasFather);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var room = new Room
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees",
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        AlagaUser User(string display) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@sending.test", Email = $"{Guid.NewGuid():N}@sending.test",
            DisplayName = display, CreatedAtUtc = now,
        };
        var maya = Child("Maya", "Santos");
        var mother = User("Ana Santos");
        var father = User("Daniel Santos");
        Contact ContactFor(AlagaUser? user, string fullName, string? email) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, Email = email, UserId = user?.Id, CreatedAtUtc = now,
        };
        var ana = ContactFor(mother, "Ana Santos", "ana@family.test");
        var daniel = ContactFor(father, "Daniel Santos", "daniel@family.test");
        var lola = ContactFor(null, "Lola Santos", null);
        var neighbour = ContactFor(null, "Ben Okafor", "ben@family.test");
        ChildContact Link(Contact contact, bool guardian, PickupPermission pickup) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, ContactId = contact.Id,
            Relationship = "Family", IsGuardian = guardian, Pickup = pickup, CreatedAtUtc = now,
            PickupNote = pickup == PickupPermission.MayNotPickUp ? "Court order of March 3, 2026." : null,
        };
        var place = new Place(organisation, centre, room, maya, Child("Leo", "Okafor"), Child("Aria", "Chen"), mother, father);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(mother, father);
        db.AddRange(organisation, centre, room, maya, place.Leo, place.Aria, ana, daniel, lola, neighbour);
        db.AddRange(
            Link(ana, guardian: true, PickupPermission.MayPickUp),
            // A guardian under a court order: no report, by email or on their page.
            Link(daniel, guardian: true, PickupPermission.MayNotPickUp),
            Link(lola, guardian: true, PickupPermission.MayPickUp),
            // Not a guardian: no report.
            Link(neighbour, guardian: false, PickupPermission.MayPickUp));
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, string? name = null, Guid? userId = null)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : place.Centre.Id, name);
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    private async Task CheckInAsync(Place place, Child child)
    {
        var user = Person(place, Role.Educator);
        var attendance = new AttendanceService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, At(8), ChildId: child.Id, RoomId: place.Room.Id))).Outcome);
    }

    private async Task<ReportEntryInput> LunchAsync(Place place, Child child, string food)
    {
        var user = Person(place, Role.Educator);
        var lunch = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, child.Id, ReportEntryKind.Meal, At(12, 10),
            Meal: MealKind.Lunch, Eaten: AmountEaten.Most, Text: food);
        Assert.Equal(AttendanceOutcome.Stored, (await new ReportService(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System)
            .RecordAsync(lunch)).Outcome);
        return lunch;
    }

    private ReportSendService SenderFor(ClaimsPrincipal user, IEmailSender email, TimeProvider time) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, time, email);

    private FamilyService FamilyFor(ClaimsPrincipal user)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var links = new PhotoLinks(new EphemeralDataProtectionProvider(), TimeProvider.System);
        return new FamilyService(database, currentUser,
            new ChildrenService(database, currentUser, TimeProvider.System, links, new FileSystemPhotoStore(Path.GetTempPath())), links, TimeProvider.System);
    }

    [Fact]
    public async Task OneTapSend_EmailsTheGuardians_ShowsOnTheirPage_AndSkipsEmptyAndRestricted()
    {
        var place = await SavedPlaceAsync("Sending by hand");
        await CheckInAsync(place, place.Maya);
        await CheckInAsync(place, place.Leo);
        await LunchAsync(place, place.Maya, "Pasta with tomato sauce");
        var outbox = new DevelopmentOutbox();
        var director = Person(place, Role.Director, "Dana Director");
        var sender = SenderFor(director, outbox, new FixedTime(At(17)));
        var mother = FamilyFor(Person(place, Role.Parent, userId: place.MayasMother.Id));
        Assert.Null(await mother.ReportAsync(place.Maya.Id, Day));
        Assert.Empty(await mother.SentReportDaysAsync(place.Maya.Id));

        var rows = await sender.TodayAsync(place.Centre.Id);
        Assert.Equal(
            [new ReportRow(place.Leo.Id, "Leo Okafor", 0, null, false, 0), new ReportRow(place.Maya.Id, "Maya Santos", 1, null, false, 1)],
            rows);

        var result = await sender.SendTodayAsync(place.Centre.Id, childId: null, "https://alaga.test/");
        Assert.Equal(new ReportSendResult(1, 1, 1, 0, 0, []), result with { Problems = [] });
        Assert.Empty(result.Problems);

        var email = Assert.Single(outbox.Newest());
        Assert.Equal("ana@family.test", email.To);
        Assert.Equal("Maya's daily report for Wednesday, November 18", email.Subject);
        Assert.Equal(
            "Here is Maya's day at Sending by hand centre on Wednesday, November 18, 2026.\n\n" +
            "12:10 PM: Lunch: Pasta with tomato sauce. Ate most.\n\nYou can also read it in Alaga:",
            email.Body);
        Assert.Equal($"https://alaga.test/app/family/{place.Maya.Id}/reports/2026-11-18", email.Link);

        // The mother sees it on her page; the father under a court order doesn't.
        Assert.Equal([Day], await mother.SentReportDaysAsync(place.Maya.Id));
        var report = await mother.ReportAsync(place.Maya.Id, Day);
        Assert.NotNull(report);
        Assert.Equal(("Maya Santos", "Sending by hand centre"), (report.ChildName, report.CentreName));
        var lunch = Assert.Single(report.Entries);
        Assert.Equal(("Pasta with tomato sauce", (string?)null), (lunch.Text, lunch.RecordedBy));
        var father = FamilyFor(Person(place, Role.Parent, userId: place.MayasFather.Id));
        Assert.Null(await father.ReportAsync(place.Maya.Id, Day));
        Assert.Empty(await father.SentReportDaysAsync(place.Maya.Id));

        // Sending everyone's again leaves Maya's alone; sending hers again sends it again.
        Assert.Equal(new ReportSendResult(0, 0, 1, 1, 0, []), (await sender.SendTodayAsync(place.Centre.Id, null, "https://alaga.test/")) with { Problems = [] });
        Assert.Equal(new ReportSendResult(1, 1, 0, 0, 0, []), (await sender.SendTodayAsync(place.Centre.Id, place.Maya.Id, "https://alaga.test/")) with { Problems = [] });
        Assert.Equal(2, outbox.Newest().Count);
        var maya = (await sender.TodayAsync(place.Centre.Id)).Single(r => r.ChildId == place.Maya.Id);
        Assert.Equal((At(17), false), (maya.LastSentAtUtc, maya.LastSentScheduled));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var sends = await db.ReportSends.Where(s => s.ChildId == place.Maya.Id).ToListAsync();
        Assert.Equal(2, sends.Count);
        Assert.All(sends, s => Assert.Equal((Day, false, 1, 1), (s.Date, s.IsScheduled, s.EntryCount, s.EmailCount)));
        var (lines, _) = await new AuditLogReader(new SignedInDatabase(fixture, director), new CurrentUser { User = director }).PageAsync(null);
        var sent = lines.First(l => l.Summary.StartsWith("Daily report sent:", StringComparison.Ordinal));
        Assert.Equal("Daily report sent: Maya Santos, Wednesday, November 18, 2026", sent.Summary);
        Assert.Equal(["Entries: 1", "Emailed to 1 guardian"], sent.Details);
        Assert.Equal("Dana Director", sent.Who);
    }

    [Fact]
    public async Task AnEmailThatDoesntGoOut_IsSaid_AndTheReportStillShowsOnThePage()
    {
        var place = await SavedPlaceAsync("Sending no mail");
        await CheckInAsync(place, place.Maya);
        await LunchAsync(place, place.Maya, "Soup");
        var sender = SenderFor(Person(place, Role.Director), new EmailNotConfigured(NullLogger<EmailNotConfigured>.Instance), new FixedTime(At(17)));

        var result = await sender.SendTodayAsync(place.Centre.Id, null, null);

        Assert.Equal((1, 0), (result.Sent, result.Emails));
        Assert.StartsWith("The email to ana@family.test didn't go out: ", Assert.Single(result.Problems));
        Assert.NotNull(await FamilyFor(Person(place, Role.Parent, userId: place.MayasMother.Id)).ReportAsync(place.Maya.Id, Day));
    }

    [Fact]
    public async Task SleepChecks_StayAtTheCentre_SoTheyArentSentOrShownToTheFamily()
    {
        // Milestone 1.6, task 3: sleep checks are the centre's supervision record, not the family's report.
        var place = await SavedPlaceAsync("Sending sleep checks");
        await CheckInAsync(place, place.Maya);
        await CheckInAsync(place, place.Leo);
        await LunchAsync(place, place.Maya, "Soup");
        var educator = Person(place, Role.Educator);
        var reports = new ReportService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        foreach (var child in new[] { place.Maya, place.Leo })
        {
            Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(new ReportEntryInput(
                Guid.NewGuid(), place.Centre.Id, child.Id, ReportEntryKind.SleepCheck, At(13, 15), Position: SleepPosition.Back))).Outcome);
        }
        var outbox = new DevelopmentOutbox();
        var sender = SenderFor(Person(place, Role.Director), outbox, new FixedTime(At(17)));

        Assert.Equal(
            [new ReportRow(place.Leo.Id, "Leo Okafor", 0, null, false, 0), new ReportRow(place.Maya.Id, "Maya Santos", 1, null, false, 1)],
            await sender.TodayAsync(place.Centre.Id));
        var result = await sender.SendTodayAsync(place.Centre.Id, childId: null, "https://alaga.test/");

        Assert.Equal((1, 1), (result.Sent, result.Emails));
        var email = Assert.Single(outbox.Newest(), m => m.Body.Contains("Sending sleep checks centre", StringComparison.Ordinal));
        Assert.DoesNotContain("Sleep check", email.Body, StringComparison.Ordinal);
        var report = await FamilyFor(Person(place, Role.Parent, userId: place.MayasMother.Id)).ReportAsync(place.Maya.Id, Day);
        Assert.Equal([ReportEntryKind.Meal], report!.Entries.Select(e => e.Kind));
        // The centre's own view of the day still has them.
        Assert.All((await reports.DayAsync(place.Centre.Id, Day)).Reports,
            r => Assert.Contains(r.Entries, e => e.Kind == ReportEntryKind.SleepCheck));
    }

    [Fact]
    public async Task TheScheduledSend_GoesAtTheCentresLocalSendTime_OnceADay()
    {
        var place = await SavedPlaceAsync("Sending scheduled");
        await CheckInAsync(place, place.Maya);
        await LunchAsync(place, place.Maya, "Rice");
        var director = Person(place, Role.Director);
        Assert.Null(await SenderFor(director, new DevelopmentOutbox(), TimeProvider.System).SetSendTimeAsync(place.Centre.Id, new TimeOnly(17, 30, 45)));
        var options = await fixture.DatabaseOptionsAsync();
        var outbox = new DevelopmentOutbox();
        async Task<int> RunAtAsync(DateTimeOffset now) =>
            await ScheduledReportSending.SendDueAsync(options, outbox, new FixedTime(now), "https://alaga.test", NullLogger.Instance);
        int Mine() => outbox.Newest().Count(m => m.To == "ana@family.test" && m.Body.Contains("Sending scheduled centre", StringComparison.Ordinal));

        await RunAtAsync(At(17, 29));
        Assert.Equal(0, Mine());
        await RunAtAsync(At(17, 30));
        Assert.Equal(1, Mine());
        await RunAtAsync(At(17, 45));
        Assert.Equal(1, Mine());

        // A report whose first entry comes after the send time goes at the next check.
        await CheckInAsync(place, place.Aria);
        await LunchAsync(place, place.Aria, "Pasta");
        await RunAtAsync(At(18));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var sends = await db.ReportSends.Where(s => s.CentreId == place.Centre.Id).OrderBy(s => s.SentAtUtc).ToListAsync();
        Assert.Equal([(place.Maya.Id, At(17, 30)), (place.Aria.Id, At(18))], sends.Select(s => (s.ChildId, s.SentAtUtc)));
        Assert.All(sends, s => Assert.True(s.IsScheduled));
        Assert.Equal(new TimeOnly(17, 30), (await db.Centres.SingleAsync(c => c.Id == place.Centre.Id)).ReportSendTime);
        var audit = await db.AuditLog.Where(a => a.EntityType == "ReportSend" && a.EntityId == sends[0].Id.ToString()).SingleAsync();
        Assert.Equal(ScheduledReportSending.ActorName, audit.ActorName);

        // With no send time, nothing goes.
        Assert.Null(await SenderFor(director, outbox, TimeProvider.System).SetSendTimeAsync(place.Centre.Id, null));
        await CheckInAsync(place, place.Leo);
        await LunchAsync(place, place.Leo, "Bread");
        await RunAtAsync(At(18, 59));
        Assert.Equal(2, await db.ReportSends.CountAsync(s => s.CentreId == place.Centre.Id));
    }

    [Fact]
    public async Task OnlyThePeopleWhoSetUpTheCentre_SendItsReports_AndAnotherOrganisationSeesNone()
    {
        var place = await SavedPlaceAsync("Sending allowed");
        var other = await SavedPlaceAsync("Sending other");
        await CheckInAsync(place, place.Maya);
        await LunchAsync(place, place.Maya, "Soup");
        var outbox = new DevelopmentOutbox();
        foreach (var role in new[] { Role.Educator, Role.BillingAdmin })
        {
            var someone = SenderFor(Person(place, role), outbox, new FixedTime(At(17)));
            Assert.Empty(await someone.CentresAsync());
            Assert.Equal("You can't send daily reports at this centre.", await someone.SetSendTimeAsync(place.Centre.Id, new TimeOnly(17, 0)));
            await Assert.ThrowsAsync<SetupRefusedException>(() => someone.SendTodayAsync(place.Centre.Id, null, null));
            await Assert.ThrowsAsync<SetupRefusedException>(() => someone.TodayAsync(place.Centre.Id));
        }
        var outsider = SenderFor(Person(other, Role.Owner), outbox, new FixedTime(At(17)));
        Assert.DoesNotContain(await outsider.CentresAsync(), c => c.Id == place.Centre.Id);
        await Assert.ThrowsAsync<SetupRefusedException>(() => outsider.SendTodayAsync(place.Centre.Id, null, null));
        Assert.Empty(outbox.Newest());

        await SenderFor(Person(place, Role.Owner), outbox, new FixedTime(At(17))).SendTodayAsync(place.Centre.Id, null, null);
        Assert.Single(outbox.Newest());
        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.ReportSends.IgnoreQueryFilters().CountAsync(s => s.CentreId == place.Centre.Id));
        // A parent of another family sees nothing.
        Assert.Null(await FamilyFor(Person(other, Role.Parent, userId: other.MayasMother.Id)).ReportAsync(place.Maya.Id, Day));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
