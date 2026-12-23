using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Announcements;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Messages;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 3, against SQL Server: a guardian turns email off or on for daily reports,
/// messages, announcements and photo updates, and each sender follows it; supply alerts always go.
/// Photo emails go at most once an hour per child, only for photos the family may see. Another
/// organisation sees and writes none of the photo emails. The tests use days in the past, so the web
/// app's own photo email send, which looks back one day, never touches them. What waits to go to the
/// families' phones (gaps in the plan, task 4) doesn't depend on the emails.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class FamilyEmailSettingsDatabaseTests(AspireAppFixture fixture)
{
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    /// <summary>A Thursday in Toronto: 9:00 local is 14:00 UTC.</summary>
    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 11, 19, hour + 5, minute, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record Place(
        Organisation Organisation, Centre Centre, Room Room, Child Maya, Child Leo, AlagaUser Ana, AlagaUser Daniel, AlagaUser Tunde,
        Guid AnaContactId);

    /// <summary>The notifications that wait to go to families' phones.</summary>
    private readonly FamilyPushQueue toPhones = new();

    /// <summary>What waits there: which kind, about which children, and what it says and opens.</summary>
    private List<(FamilyNews Kind, Guid[] About, FamilyNote Note)> ToPhones()
    {
        var waiting = new List<(FamilyNews, Guid[], FamilyNote)>();
        while (toPhones.Reader.TryRead(out var push))
        {
            Assert.Null(push.ContactId);
            waiting.Add((push.Kind, [.. push.ChildIds], push.Note()));
        }
        return waiting;
    }

    private const string AnaEmail = "ana@settings.test";
    private const string CarlosEmail = "carlos@settings.test";
    private const string TundeEmail = "tunde@settings.test";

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
        AlagaUser User(string displayName) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@settings.test", Email = $"{Guid.NewGuid():N}@settings.test",
            DisplayName = displayName, CreatedAtUtc = now,
        };
        var maya = Child("Maya", "Santos");
        var leo = Child("Leo", "Okafor");
        var (ana, daniel, tunde) = (User("Ana Santos"), User("Daniel Santos"), User("Tunde Okafor"));
        Contact Contact(string fullName, string email, Guid? userId) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, Email = email, UserId = userId, CreatedAtUtc = now,
        };
        // Ana and Carlos are Maya's guardians; Daniel may not pick her up; Tunde is Leo's guardian.
        var anaContact = Contact("Ana Santos", AnaEmail, ana.Id);
        var carlos = Contact("Carlos Santos", CarlosEmail, null);
        var danielContact = Contact("Daniel Santos", "daniel@settings.test", daniel.Id);
        var tundeContact = Contact("Tunde Okafor", TundeEmail, tunde.Id);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(ana, daniel, tunde);
        db.AddRange(organisation, centre, room, maya, leo, anaContact, carlos, danielContact, tundeContact);
        foreach (var (child, contact, pickup) in new[]
        {
            (maya, anaContact, PickupPermission.MayPickUp), (maya, carlos, PickupPermission.MayPickUp),
            (maya, danielContact, PickupPermission.MayNotPickUp), (leo, tundeContact, PickupPermission.MayPickUp),
        })
        {
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                Relationship = "Parent", IsGuardian = true, Pickup = pickup, CreatedAtUtc = now,
            });
        }
        // Maya's family agreed to photos; Leo's declined.
        db.AddRange(
            new PhotoConsent { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = maya.Id, IsGiven = true, GivenBy = "Ana Santos", RecordedAtUtc = now },
            new PhotoConsent { Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = leo.Id, IsGiven = false, GivenBy = "Tunde Okafor", RecordedAtUtc = now });
        await db.SaveChangesAsync();
        return new Place(organisation, centre, room, maya, leo, ana, daniel, tunde, anaContact.Id);
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? userId = null)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : place.Centre.Id, "Dana Director");
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    private FamilyService FamilyFor(ClaimsPrincipal user, TimeProvider? time = null)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var clock = time ?? TimeProvider.System;
        var children = new ChildrenService(database, currentUser, clock, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        return new FamilyService(database, currentUser, children, Links, clock);
    }

    private FamilyEmailSettingsService SettingsFor(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, FamilyFor(user));

    private FamilyEmailSettingsService Settings(Place place, AlagaUser user) => SettingsFor(Person(place, Role.Parent, user.Id));

    private MessageService MessagesFor(ClaimsPrincipal user, IEmailSender email) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, FamilyFor(user), email,
            new ConfigurationBuilder().Build(), NullLogger<MessageService>.Instance, toFamilies: toPhones);

    private AnnouncementService AnnouncementsFor(ClaimsPrincipal user, IEmailSender email) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, TimeProvider.System, FamilyFor(user), email, toFamilies: toPhones);

    private static readonly FamilyNewsChoices AllOn = new(true, true, true, true);
    private static readonly FamilyNewsChoices AllOff = new(false, false, false, false);

    private static List<string> To(DevelopmentOutbox outbox, Func<EmailMessage, bool> which) =>
        outbox.Newest().Where(which).Select(m => m.To).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public async Task EachKindOfEmail_FollowsTheGuardiansSetting_AndSupplyAlertsAlwaysGo()
    {
        var place = await SavedPlaceAsync("Email settings");
        var director = Person(place, Role.Director);
        var educator = Person(place, Role.Educator);

        // Everything is on to begin with, and the page says where the emails go.
        var before = await Settings(place, place.Ana).LoadAsync();
        Assert.Equal(AllOn, before!.Choices);
        Assert.Equal([AnaEmail], before.Addresses);

        Assert.Null(await Settings(place, place.Ana).SaveAsync(AllOff));
        Assert.Equal(AllOff, (await Settings(place, place.Ana).LoadAsync())!.Choices);

        // A daily report: Carlos gets it; Ana doesn't, and the Daily reports page counts one email.
        var attendance = new AttendanceService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await attendance.RecordAsync(new AttendanceInput(
            Guid.NewGuid(), place.Centre.Id, AttendanceKind.ChildCheckedIn, At(8), ChildId: place.Maya.Id, RoomId: place.Room.Id))).Outcome);
        var reports = new ReportService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System);
        Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(new ReportEntryInput(
            Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.Meal, At(12, 10), Meal: MealKind.Lunch, Eaten: AmountEaten.Most, Text: "Pasta"))).Outcome);
        var outbox = new DevelopmentOutbox();
        var reportSender = new ReportSendService(new SignedInDatabase(fixture, director), new CurrentUser { User = director }, new FixedTime(At(17)), outbox, toFamilies: toPhones);
        Assert.Equal(1, (await reportSender.TodayAsync(place.Centre.Id)).Single(r => r.ChildId == place.Maya.Id).FamilyEmails);
        await reportSender.SendTodayAsync(place.Centre.Id, place.Maya.Id, null);
        Assert.Equal([CarlosEmail], To(outbox, m => m.Subject.Contains("daily report", StringComparison.Ordinal)));

        // A supply alert: both, whatever the settings.
        var alert = new ReportEntryInput(Guid.NewGuid(), place.Centre.Id, place.Maya.Id, ReportEntryKind.SupplyAlert, At(13), Supply: Supply.Diapers);
        Assert.Equal(AttendanceOutcome.Stored, (await reports.RecordAsync(alert)).Outcome);
        await using (var db = await OpenAsAsync(place, SupplyAlertSending.ActorName))
        {
            await SupplyAlertSending.SendAsync(db, outbox, [alert.EntryId], null, At(13, 1), toPhones);
        }
        Assert.Equal([AnaEmail, CarlosEmail], To(outbox, m => m.Subject.StartsWith("Supply alert", StringComparison.Ordinal)));

        // The centre's reply to a message: Carlos.
        Assert.Null(await MessagesFor(director, outbox).SendFromCentreAsync(place.Maya.Id, "Maya had a great day."));
        Assert.Equal([CarlosEmail], To(outbox, m => m.Subject.StartsWith("New message", StringComparison.Ordinal)));

        // An announcement: Carlos and Tunde, not Ana.
        var (problem, sent) = await AnnouncementsFor(director, outbox).CreateAsync(
            new AnnouncementInput(place.Centre.Id, null, "Closed Monday", "For the holiday."), null);
        Assert.Null(problem);
        Assert.Equal(2, sent!.Emails);
        Assert.Equal([CarlosEmail, TundeEmail], To(outbox, m => m.Subject.EndsWith("Closed Monday", StringComparison.Ordinal)));

        // For their phones there is one of each, whoever turned the emails off. It says what is new, not what
        // staff wrote: only a supply alert and an announcement's title are in the open.
        var family = $"/app/family/{place.Maya.Id}";
        Assert.Equal(
        [
            (FamilyNews.DailyReport, "Maya's daily report for Thursday, November 19", $"{family}/reports/2026-11-19"),
            (FamilyNews.SupplyAlert, "Maya: Please bring diapers.", family),
            (FamilyNews.Message, "New message about Maya", $"{family}/messages"),
            (FamilyNews.Announcement, "Closed Monday", "/app/family"),
        ], ToPhones().Select(p => (p.Kind, p.Note.Text, p.Note.Path)));

        // Turned back on, Ana gets the next reply.
        Assert.Null(await Settings(place, place.Ana).SaveAsync(AllOn));
        Assert.Null(await MessagesFor(director, outbox).SendFromCentreAsync(place.Maya.Id, "See you tomorrow."));
        Assert.Equal(
            [AnaEmail, CarlosEmail, CarlosEmail],
            To(outbox, m => m.Subject.StartsWith("New message", StringComparison.Ordinal)));

        // Both changes are in the audit log, as changes to Ana's contact.
        await using var check = await fixture.OpenDatabaseAsync(TenantScope.System);
        var changes = await check.AuditLog
            .Where(a => a.EntityType == "Contact" && a.EntityId == place.AnaContactId.ToString() && a.Action == AuditAction.Modified)
            .OrderBy(a => a.Id)
            .ToListAsync();
        Assert.Equal(2, changes.Count);
        var (summary, details) = Alaga.Web.Auditing.AuditWords.Describe("Contact", AuditAction.Modified, changes[0].Changes, "Ana Santos");
        Assert.Equal("Changed contact Ana Santos", summary);
        Assert.Equal(
            new[] { "Announcement emails: on → off", "Daily report emails: on → off", "Message emails: on → off", "Photo emails: on → off" },
            details.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task OnlyAGuardianWhoMaySeeTheChild_HasSettings()
    {
        var place = await SavedPlaceAsync("Settings who");
        // Daniel may not pick Maya up, so he sees nothing of her and gets no email about her.
        Assert.Null(await Settings(place, place.Daniel).LoadAsync());
        Assert.Equal(FamilyEmailSettingsService.NotAGuardian, await Settings(place, place.Daniel).SaveAsync(AllOff));
        // Staff aren't guardians.
        Assert.Null(await SettingsFor(Person(place, Role.Director)).LoadAsync());
        Assert.Equal(FamilyEmailSettingsService.NotAGuardian, await SettingsFor(Person(place, Role.Director)).SaveAsync(AllOff));
        // Tunde's settings are his own: turning his off leaves Ana's on.
        Assert.Null(await Settings(place, place.Tunde).SaveAsync(AllOff));
        Assert.Equal(AllOn, (await Settings(place, place.Ana).LoadAsync())!.Choices);
        Assert.Equal(AllOff, (await Settings(place, place.Tunde).LoadAsync())!.Choices);

        // Ana signed in to another organisation, with no contact there, has no settings there.
        var other = await SavedPlaceAsync("Settings elsewhere");
        var anaElsewhere = SettingsFor(Person(other, Role.Parent, place.Ana.Id));
        Assert.Null(await anaElsewhere.LoadAsync());
        Assert.Equal(FamilyEmailSettingsService.NotAGuardian, await anaElsewhere.SaveAsync(AllOff));
        Assert.Equal(AllOn, (await Settings(place, place.Ana).LoadAsync())!.Choices);
    }

    [Fact]
    public async Task PhotoEmails_GoAtMostHourly_OnlyForSharedPhotos_AndStopWhenTurnedOff()
    {
        var place = await SavedPlaceAsync("Photo emails");
        var outbox = new DevelopmentOutbox();
        var t0 = At(10);
        await PhotoAsync(place, t0, place.Maya);
        // Leo's family declined photos: this one goes to no family, and Leo's own photo isn't shared either.
        await PhotoAsync(place, t0, place.Maya, place.Leo);
        await PhotoAsync(place, t0, place.Leo);

        // Not before the photos have settled for five minutes.
        Assert.Equal(0, (await SendAsync(place, outbox, t0.AddMinutes(3))).Sent);
        Assert.Empty(outbox.Newest());

        var first = await SendAsync(place, outbox, t0.AddMinutes(6));
        Assert.Equal((1, 2), (first.Sent, first.Delivered));
        Assert.Equal([AnaEmail, CarlosEmail], To(outbox, _ => true));
        var email = outbox.Newest()[0];
        Assert.Equal("A new photo of Maya", email.Subject);
        Assert.Equal(
            $"{place.Centre.Name} shared a new photo of Maya.\n\n" +
            "You get this email at most once an hour. To stop it, open Emails and notifications from My children in Alaga.\n\n" +
            "See it on Maya's page in Alaga:",
            email.Body);
        Assert.Equal($"https://alaga.test/app/family/{place.Maya.Id}", email.Link);

        // More photos within the hour wait for it to pass, then go in one email.
        await PhotoAsync(place, t0.AddMinutes(10), place.Maya);
        await PhotoAsync(place, t0.AddMinutes(20), place.Maya);
        Assert.Equal(0, (await SendAsync(place, outbox, t0.AddMinutes(30))).Sent);
        Assert.Equal(0, (await SendAsync(place, outbox, t0.AddMinutes(65))).Sent);
        Assert.Equal(1, (await SendAsync(place, outbox, t0.AddMinutes(66))).Sent);
        Assert.Equal(["2 new photos of Maya", "2 new photos of Maya"], outbox.Newest().Take(2).Select(m => m.Subject));
        // As often on their phones as by email.
        Assert.Equal(
            [new($"{place.Centre.Name}", "A new photo of Maya", $"/app/family/{place.Maya.Id}", $"photos-{place.Maya.Id:N}"), new(place.Centre.Name, "2 new photos of Maya", $"/app/family/{place.Maya.Id}", $"photos-{place.Maya.Id:N}")],
            ToPhones().Select(p => p.Note));
        // Nothing new: nothing sent.
        Assert.Equal(0, (await SendAsync(place, outbox, t0.AddMinutes(200))).Sent);

        // Ana turns photo emails off: the next goes to Carlos alone, and is still recorded.
        Assert.Null(await Settings(place, place.Ana).SaveAsync(new FamilyNewsChoices(true, true, true, Photos: false)));
        await PhotoAsync(place, t0.AddMinutes(210), place.Maya);
        var third = await SendAsync(place, outbox, t0.AddMinutes(220));
        Assert.Equal((1, 1), (third.Sent, third.Delivered));
        Assert.Equal(CarlosEmail, outbox.Newest()[0].To);
        Assert.Equal(5, outbox.Newest().Count);

        // Two servers at once: one email.
        await PhotoAsync(place, t0.AddMinutes(300), place.Maya);
        var both = await Task.WhenAll(SendAsync(place, outbox, t0.AddMinutes(320)), SendAsync(place, outbox, t0.AddMinutes(320)));
        Assert.Equal(1, both.Sum(r => r.Sent));
        Assert.Equal(6, outbox.Newest().Count);

        // Each send follows the one before it, and the audit log has them.
        await using var check = await fixture.OpenDatabaseAsync(TenantScope.System);
        var sends = await check.PhotoEmailSends.Where(s => s.OrganisationId == place.Organisation.Id).OrderBy(s => s.SentAtUtc).ToListAsync();
        Assert.Equal([place.Maya.Id], sends.Select(s => s.ChildId).Distinct());
        Assert.Equal([1, 2, 1, 1], sends.Select(s => s.PhotoCount));
        Assert.Equal([2, 2, 1, 1], sends.Select(s => s.EmailCount));
        Assert.Equal([null, sends[0].Id, sends[1].Id, sends[2].Id], sends.Select(s => s.PreviousSendId));
        var ids = sends.Select(s => s.Id.ToString()).ToList();
        Assert.Equal(4, await check.AuditLog.CountAsync(a => a.EntityType == "PhotoEmailSend" && ids.Contains(a.EntityId)));
    }

    [Fact]
    public async Task APhotoEmail_IsntHeldByASendAfterNow_AndLeavesOutPhotosOlderThanADay()
    {
        var place = await SavedPlaceAsync("Photo emails clock");
        var outbox = new DevelopmentOutbox();
        var t0 = At(10);
        await PhotoAsync(place, t0, place.Maya);
        Assert.Equal(1, (await SendAsync(place, outbox, t0.AddMinutes(10))).Sent);

        // The demo clock moved back a day: the later send doesn't hold this one back.
        await PhotoAsync(place, t0.AddDays(-1), place.Maya);
        Assert.Equal(1, (await SendAsync(place, outbox, t0.AddDays(-1).AddMinutes(10))).Sent);

        // Photos older than a day (the website was down) aren't mentioned.
        await PhotoAsync(place, t0.AddDays(2), place.Maya);
        await PhotoAsync(place, t0.AddDays(4), place.Maya);
        Assert.Equal(1, (await SendAsync(place, outbox, t0.AddDays(4).AddMinutes(10))).Sent);
        Assert.Equal("A new photo of Maya", outbox.Newest()[0].Subject);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfThePhotoEmails()
    {
        var place = await SavedPlaceAsync("Photo emails mine");
        var other = await SavedPlaceAsync("Photo emails theirs");
        await PhotoAsync(place, At(10), place.Maya);
        var outbox = new DevelopmentOutbox();
        // Their send sees none of our photos.
        Assert.Equal(0, (await SendAsync(other, outbox, At(10, 10))).Sent);
        Assert.Equal(1, (await SendAsync(place, outbox, At(10, 10))).Sent);

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.PhotoEmailSends.IgnoreQueryFilters().CountAsync(s => s.OrganisationId == place.Organisation.Id));
        theirs.PhotoEmailSends.Add(new PhotoEmailSend
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, ChildId = place.Maya.Id,
            SentAtUtc = At(12), UpToUtc = At(12),
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }

    /// <summary>A photo of <paramref name="children"/> that reached the server at <paramref name="receivedAt"/>.</summary>
    private async Task PhotoAsync(Place place, DateTimeOffset receivedAt, params Child[] children)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var photo = new Photo
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, RoomId = place.Room.Id,
            TakenAtUtc = receivedAt, ReceivedAtUtc = receivedAt,
        };
        photo.Tags.AddRange(children.Select(c => new PhotoTag { Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, PhotoId = photo.Id, ChildId = c.Id }));
        db.Photos.Add(photo);
        await db.SaveChangesAsync();
    }

    private async Task<PhotoEmailResult> SendAsync(Place place, DevelopmentOutbox outbox, DateTimeOffset now)
    {
        await using var db = await OpenAsAsync(place, PhotoEmailSending.ActorName);
        return await PhotoEmailSending.SendAsync(db, outbox, "https://alaga.test/", now, toPhones);
    }

    private async Task<AlagaDbContext> OpenAsAsync(Place place, string actor) =>
        new(await fixture.DatabaseOptionsAsync(), new FixedTenantContext(TenantScope.ForOrganisation(place.Organisation.Id)),
            new FixedAuditActor(null, actor), TimeProvider.System);
}
