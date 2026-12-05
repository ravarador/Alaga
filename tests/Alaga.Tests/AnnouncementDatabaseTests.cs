using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios;
using Alaga.Web.Announcements;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 2: announcements, against SQL Server. One sent now reaches every family at
/// the centre, or one room's, once each, on their pages and by email; one scheduled goes at its
/// local time, once, and one cancelled never goes; only the people who set up the centre write
/// them; another organisation sees and writes none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class AnnouncementDatabaseTests(AspireAppFixture fixture)
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Place(
        Organisation Organisation, Centre Centre, Centre West, Room BusyBees, Room TinySteps, Room WestRoom,
        Child Maya, Child Leo, Child Ava, AlagaUser Ana, AlagaUser Daniel, AlagaUser Tunde, AlagaUser Kim,
        string AnaEmail, string CarlosEmail, string DanielEmail, string TundeEmail, string KimEmail);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        Room Room(Centre at, string roomName) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = at.Id, Name = roomName,
            AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now,
        };
        var busyBees = Room(centre, "Busy Bees");
        var tinySteps = Room(centre, "Tiny Steps");
        var westRoom = Room(west, "West room");
        Child Child(Room room, string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = room.CentreId, RoomId = room.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        AlagaUser User(string displayName) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@announcements.test", Email = $"{Guid.NewGuid():N}@announcements.test",
            DisplayName = displayName, CreatedAtUtc = now,
        };
        var maya = Child(busyBees, "Maya", "Santos");
        var leo = Child(busyBees, "Leo", "Okafor");
        var ava = Child(tinySteps, "Ava", "Santos");
        var westChild = Child(westRoom, "Noah", "Martin");
        var (ana, daniel, tunde, kim) = (User("Ana Santos"), User("Daniel Santos"), User("Tunde Okafor"), User("Kim Lee"));
        var carlosEmail = $"{Guid.NewGuid():N}@announcements.test";
        var place = new Place(organisation, centre, west, busyBees, tinySteps, westRoom, maya, leo, ava, ana, daniel, tunde, kim,
            ana.Email!, carlosEmail, daniel.Email!, tunde.Email!, kim.Email!);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(ana, daniel, tunde, kim);
        db.AddRange(organisation, centre, west, busyBees, tinySteps, westRoom, maya, leo, ava, westChild);
        Contact Contact(string fullName, string email, Guid? userId) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = fullName, Email = email, UserId = userId, CreatedAtUtc = now,
        };
        var anaContact = Contact("Ana Santos", ana.Email!, ana.Id);
        var carlos = Contact("Carlos Santos", carlosEmail, null);
        var danielContact = Contact("Daniel Santos", daniel.Email!, daniel.Id);
        var tundeContact = Contact("Tunde Okafor", tunde.Email!, tunde.Id);
        var kimContact = Contact("Kim Lee", kim.Email!, kim.Id);
        db.AddRange(anaContact, carlos, danielContact, tundeContact, kimContact);
        // Ana is the guardian of Maya (Busy Bees) and Ava (Tiny Steps); Kim of Ava too; Daniel may not pick Maya up.
        foreach (var (child, contact, pickup) in new[]
        {
            (maya, anaContact, PickupPermission.MayPickUp), (maya, carlos, PickupPermission.MayPickUp),
            (maya, danielContact, PickupPermission.MayNotPickUp), (leo, tundeContact, PickupPermission.MayPickUp),
            (ava, anaContact, PickupPermission.MayPickUp), (ava, kimContact, PickupPermission.MayPickUp),
        })
        {
            db.Add(new ChildContact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, ChildId = child.Id, ContactId = contact.Id,
                Relationship = "Parent", IsGuardian = true, Pickup = pickup, CreatedAtUtc = now,
            });
        }
        await db.SaveChangesAsync();
        return place;
    }

    private static ClaimsPrincipal Person(Place place, Role role, Guid? userId = null, Guid? centreId = null)
    {
        var person = SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : centreId ?? place.Centre.Id, "Dana Director");
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    private AnnouncementService ServiceFor(ClaimsPrincipal user, IEmailSender? email = null, TimeProvider? time = null)
    {
        var database = new SignedInDatabase(fixture, user);
        var currentUser = new CurrentUser { User = user };
        var clock = time ?? TimeProvider.System;
        var children = new ChildrenService(database, currentUser, clock, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        var family = new FamilyService(database, currentUser, children, Links, clock);
        return new AnnouncementService(database, currentUser, clock, family, email ?? new DevelopmentOutbox());
    }

    private AnnouncementService Director(Place place, IEmailSender? email = null, TimeProvider? time = null) =>
        ServiceFor(Person(place, Role.Director), email, time);

    private AnnouncementService Parent(Place place, AlagaUser user) => ServiceFor(Person(place, Role.Parent, user.Id));

    private static List<EmailMessage> Mine(DevelopmentOutbox outbox, string title) => outbox.Newest().Where(e => e.Subject.EndsWith(title, StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task OneSentNow_ReachesEveryFamilyAtTheCentre_OnceEach_OnTheirPagesAndByEmail()
    {
        var place = await SavedPlaceAsync("Announce now");
        var outbox = new DevelopmentOutbox();
        var (problem, sent) = await Director(place, outbox).CreateAsync(
            new AnnouncementInput(place.Centre.Id, null, "  Closed Monday  ", "We're closed on Monday for the holiday."), "https://alaga.example/");
        Assert.Null(problem);
        Assert.Equal(1, sent!.Sent);
        Assert.Equal(4, sent.Emails);
        Assert.Empty(sent.Problems);

        // One email to each guardian who may see a child at the centre: Ana once, though she has two children there; not Daniel.
        var emails = Mine(outbox, "Closed Monday");
        Assert.Equal(
            new[] { place.AnaEmail, place.CarlosEmail, place.TundeEmail, place.KimEmail }.Order(StringComparer.Ordinal),
            emails.Select(e => e.To).Order(StringComparer.Ordinal));
        var email = emails[0];
        Assert.Equal($"{place.Centre.Name}: Closed Monday", email.Subject);
        Assert.StartsWith($"Dana Director at {place.Centre.Name} sent this to every family at the centre:\n\nClosed Monday\n\nWe're closed on Monday for the holiday.\n\nSent at ", email.Body);
        Assert.Equal("https://alaga.example/app/family", email.Link);

        // Families see it on their pages: Ana once, on each child's page too; Daniel never.
        var forAna = await Parent(place, place.Ana).ForFamilyAsync();
        var seen = Assert.Single(forAna);
        Assert.Equal(("Closed Monday", "We're closed on Monday for the holiday.", "Dana Director", place.Centre.Name, (string?)null),
            (seen.Title, seen.Text, seen.From, seen.CentreName, seen.RoomName));
        Assert.Equal(TimeSpan.FromHours(-5), seen.SentAt.Offset); // Toronto in December
        Assert.Single(await Parent(place, place.Ana).ForFamilyAsync(place.Ava.Id));
        Assert.Single(await Parent(place, place.Tunde).ForFamilyAsync());
        Assert.Empty(await Parent(place, place.Daniel).ForFamilyAsync());
        Assert.Empty(await Parent(place, place.Daniel).ForFamilyAsync(place.Maya.Id));

        var row = Assert.Single(await Director(place).ListAsync(place.Centre.Id));
        Assert.Equal(("Closed Monday", 3, (int?)4, "Dana Director"), (row.Title, row.Children, row.Emails, row.CreatedByName));
        Assert.NotNull(row.SentAtUtc);
        // The director of this centre doesn't see the other centre's.
        await Assert.ThrowsAsync<Alaga.Web.Setup.SetupRefusedException>(() => Director(place).ListAsync(place.West.Id));
    }

    [Fact]
    public async Task OneToARoom_ReachesOnlyThatRoomsFamilies()
    {
        var place = await SavedPlaceAsync("Announce room");
        var outbox = new DevelopmentOutbox();
        var (problem, sent) = await Director(place, outbox).CreateAsync(
            new AnnouncementInput(place.Centre.Id, place.TinySteps.Id, "Pyjama day", "Friday is pyjama day in Tiny Steps."), null);
        Assert.Null(problem);
        Assert.Equal(2, sent!.Emails);
        Assert.Equal(new[] { place.AnaEmail, place.KimEmail }.Order(StringComparer.Ordinal), Mine(outbox, "Pyjama day").Select(e => e.To).Order(StringComparer.Ordinal));
        Assert.StartsWith($"Dana Director at {place.Centre.Name} sent this to the families in Tiny Steps:", Mine(outbox, "Pyjama day")[0].Body);
        Assert.EndsWith("You can also see it in Alaga, under My children.", Mine(outbox, "Pyjama day")[0].Body);

        Assert.Equal("Tiny Steps", Assert.Single(await Parent(place, place.Kim).ForFamilyAsync()).RoomName);
        Assert.Single(await Parent(place, place.Ana).ForFamilyAsync(place.Ava.Id));
        Assert.Empty(await Parent(place, place.Ana).ForFamilyAsync(place.Maya.Id));
        Assert.Empty(await Parent(place, place.Tunde).ForFamilyAsync());

        // A room of another centre can't be chosen.
        Assert.Equal("That room isn't at this centre.", (await Director(place).CreateAsync(
            new AnnouncementInput(place.Centre.Id, place.WestRoom.Id, "Wrong room", "Hello"), null)).Problem);
    }

    [Fact]
    public async Task OneScheduled_GoesAtItsLocalTime_Once_AndOneCancelled_NeverGoes()
    {
        var place = await SavedPlaceAsync("Announce later");
        var outbox = new DevelopmentOutbox();
        var time = new SettableTime(DateTimeOffset.UtcNow);
        var director = Director(place, outbox, time);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.Now, Toronto).DateTime).AddDays(2);

        // What can't be scheduled.
        Assert.Equal("Give the announcement a title.", (await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, " ", "Hi", day, new(8, 0)), null)).Problem);
        Assert.Equal("Write the announcement.", (await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Hi", null, day, new(8, 0)), null)).Problem);
        Assert.Equal("Choose both the day and the time to send it, or send it now.",
            (await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Hi", "Hi", day, null), null)).Problem);
        Assert.Equal($"{AnnouncementService.Describe(day.AddDays(-3).ToDateTime(new TimeOnly(8, 0)))} has passed. Choose a later time, or send it now.",
            (await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Hi", "Hi", day.AddDays(-3), new(8, 0)), null)).Problem);
        Assert.Equal("That's more than a year away. Choose a time within the next year.",
            (await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Hi", "Hi", day.AddDays(400), new(8, 0)), null)).Problem);
        // 2:30 AM on the second Sunday of March 2027 doesn't happen in Toronto: the clocks go forward.
        Assert.Equal("2:30 AM doesn't happen on March 14: the clocks go forward then. Choose another time.",
            (await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Hi", "Hi", new DateOnly(2027, 3, 14), new(2, 30)), null)).Problem);

        Assert.Equal((null, null), await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Picture day", "Picture day is at 9.", day, new(8, 0, 40)), null));
        Assert.Equal((null, null), await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Not this one", "Cancelled.", day, new(8, 0)), null));
        var rows = await director.ListAsync(place.Centre.Id);
        Assert.All(rows, r => Assert.Equal(day.ToDateTime(new TimeOnly(8, 0)), r.SendAtLocal));
        Assert.Null(await director.CancelAsync(rows.Single(r => r.Title == "Not this one").Id));

        // Local 7:59 AM that day: not yet. 8:00 AM: it goes, once.
        var eight = DemoClockUtc(day, new TimeOnly(8, 0));
        time.Now = eight.AddMinutes(-1);
        await SendDueAsync(outbox, time);
        Assert.Empty(Mine(outbox, "Picture day"));
        time.Now = eight;
        await SendDueAsync(outbox, time);
        Assert.Equal(4, Mine(outbox, "Picture day").Count);
        time.Now = eight.AddMinutes(5);
        await SendDueAsync(outbox, time);
        Assert.Equal(4, Mine(outbox, "Picture day").Count);
        Assert.Empty(Mine(outbox, "Not this one"));

        rows = await director.ListAsync(place.Centre.Id);
        var picture = rows.Single(r => r.Title == "Picture day");
        Assert.Equal((eight, 3), (picture.SentAtUtc, picture.Children));
        var cancelled = rows.Single(r => r.Title == "Not this one");
        Assert.Equal(("Dana Director", (DateTimeOffset?)null), (cancelled.CancelledByName, cancelled.SentAtUtc));
        Assert.Equal("It has gone to families already, so it can't be cancelled.", await director.CancelAsync(picture.Id));
        Assert.Equal("Picture day", Assert.Single(await Parent(place, place.Tunde).ForFamilyAsync()).Title);

        // The audit log has each step, under the send's name for the scheduled send.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var log = await db.AuditLog.Where(a => a.EntityId == picture.Id.ToString()).OrderBy(a => a.Id).ToListAsync();
        Assert.Equal([(AuditAction.Added, "Dana Director"), (AuditAction.Modified, AnnouncementSending.ActorName)], log.Select(a => (a.Action, a.ActorName)));
        Assert.Equal(3, await db.AuditLog.CountAsync(a => a.EntityType == "AnnouncementRecipient" && a.Changes.Contains(picture.Id.ToString())));
    }

    [Fact]
    public async Task Sending_AndCancelling_CantBothHappen_AndTwoSendsSendOnce()
    {
        var place = await SavedPlaceAsync("Announce race");
        var time = new SettableTime(DateTimeOffset.UtcNow);
        var director = Director(place, time: time);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.Now, Toronto).DateTime).AddDays(2);
        await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Race one", "Hello", day, new(9, 0)), null);
        await director.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Race two", "Hello", day, new(9, 0)), null);
        var rows = await director.ListAsync(place.Centre.Id);
        var one = rows.Single(r => r.Title == "Race one").Id;
        var two = rows.Single(r => r.Title == "Race two").Id;

        // A send that loaded it before a cancel can't then send it.
        await using (var sender = await OpenAsSendAsync(place, time))
        {
            var loaded = await sender.Announcements.SingleAsync(a => a.Id == one);
            Assert.Null(await director.CancelAsync(one));
            loaded.SentAtUtc = time.Now;
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => sender.SaveChangesAsync());
        }

        // Two sends at once: it goes once.
        time.Now = DemoClockUtc(day, new TimeOnly(9, 0));
        var outbox = new DevelopmentOutbox();
        await using var first = await OpenAsSendAsync(place, time);
        await using var second = await OpenAsSendAsync(place, time);
        var results = await Task.WhenAll(
            AnnouncementSending.SendAsync(first, outbox, [one, two], null, time.Now),
            AnnouncementSending.SendAsync(second, outbox, [one, two], null, time.Now));
        Assert.Equal(1, results.Sum(r => r.Sent));
        Assert.Equal(4, Mine(outbox, "Race two").Count);
        Assert.Empty(Mine(outbox, "Race one"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(3, await db.AnnouncementRecipients.CountAsync(r => r.AnnouncementId == two));
        Assert.Equal(0, await db.AnnouncementRecipients.CountAsync(r => r.AnnouncementId == one));
        // The database refuses one both sent and cancelled.
        var cancelledOne = await db.Announcements.SingleAsync(a => a.Id == one);
        cancelledOne.SentAtUtc = time.Now;
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_Announcements_SentOrCancelled", refused.InnerException!.Message);
    }

    [Fact]
    public async Task OnlyThePeopleWhoSetUpTheCentre_WriteOrCancel()
    {
        var place = await SavedPlaceAsync("Announce who");
        var input = new AnnouncementInput(place.Centre.Id, null, "Hello", "Hello");
        Assert.Equal(AnnouncementService.NotAllowed, (await ServiceFor(Person(place, Role.Educator)).CreateAsync(input, null)).Problem);
        Assert.Equal(AnnouncementService.NotAllowed, (await ServiceFor(Person(place, Role.Director, centreId: place.West.Id)).CreateAsync(input, null)).Problem);
        Assert.Equal(AnnouncementService.NotAllowed, (await Parent(place, place.Ana).CreateAsync(input, null)).Problem);
        Assert.Equal(AnnouncementService.NotAllowed, (await ServiceFor(Person(place, Role.BillingAdmin)).CreateAsync(input, null)).Problem);
        await Assert.ThrowsAsync<Alaga.Web.Setup.SetupRefusedException>(() => ServiceFor(Person(place, Role.Educator)).ListAsync(place.Centre.Id));
        Assert.Empty(await ServiceFor(Person(place, Role.Educator)).CentresAsync());
        Assert.Equal(new[] { place.Centre.Id, place.West.Id }.Order(), (await ServiceFor(Person(place, Role.Owner)).CentresAsync()).Select(c => c.Id).Order());

        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime).AddDays(2);
        Assert.Null((await Director(place).CreateAsync(input with { Date = day, Time = new TimeOnly(8, 0) }, null)).Problem);
        var id = Assert.Single(await Director(place).ListAsync(place.Centre.Id)).Id;
        Assert.Equal(AnnouncementService.NotAllowed, await ServiceFor(Person(place, Role.Educator)).CancelAsync(id));
        Assert.Equal(AnnouncementService.NotAllowed, await ServiceFor(Person(place, Role.Director, centreId: place.West.Id)).CancelAsync(id));
        Assert.Null(Assert.Single(await Director(place).ListAsync(place.Centre.Id)).CancelledAtUtc);
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfTheAnnouncements()
    {
        var place = await SavedPlaceAsync("Announce mine");
        var other = await SavedPlaceAsync("Announce theirs");
        Assert.Null((await Director(place).CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Ours", "Ours"), null)).Problem);

        var theirDirector = ServiceFor(SignedInDatabase.Person(other.Organisation.Id, Role.Director, centreId: null));
        Assert.Equal(AnnouncementService.NotAllowed, (await theirDirector.CreateAsync(new AnnouncementInput(place.Centre.Id, null, "Theirs", "Theirs"), null)).Problem);
        Assert.Empty(await theirDirector.ListAsync(place.Centre.Id));
        Assert.Empty(await Parent(other, other.Ana).ForFamilyAsync());

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.Announcements.IgnoreQueryFilters().CountAsync(a => a.OrganisationId == place.Organisation.Id));
        Assert.Equal(0, await theirs.AnnouncementRecipients.IgnoreQueryFilters().CountAsync(r => r.OrganisationId == place.Organisation.Id));
        theirs.Announcements.Add(new Announcement
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, Title = "Outsider", Text = "Hello",
            SendAtLocal = DateTime.Now, TimeZoneId = "America/Toronto", CreatedAtUtc = DateTimeOffset.UtcNow, CreatedByName = "Outsider",
        });
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }

    private static DateTimeOffset DemoClockUtc(DateOnly day, TimeOnly at) =>
        Alaga.Web.Demo.DemoClock.UtcFor(day, at, Toronto).Utc!.Value;

    private async Task<AlagaDbContext> OpenAsSendAsync(Place place, TimeProvider time)
    {
        var options = await fixture.DatabaseOptionsAsync();
        return new AlagaDbContext(options, new FixedTenantContext(TenantScope.ForOrganisation(place.Organisation.Id)), new FixedAuditActor(null, AnnouncementSending.ActorName), time);
    }

    private async Task SendDueAsync(DevelopmentOutbox outbox, TimeProvider time) =>
        await AnnouncementSending.SendDueAsync(await fixture.DatabaseOptionsAsync(), outbox, time, null, NullLogger.Instance);
}
