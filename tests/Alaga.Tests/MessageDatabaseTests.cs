using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Messages;
using Alaga.Web.Photos;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 1.5, task 1: messages between a family and the centre, against SQL Server. A
/// guardian writes; the child's other guardians see the same conversation; an unlocked tablet sees
/// how many are new, opening them marks them read, and a reply goes to the guardians by email.
/// Nobody else reads or writes; messages can't be changed or deleted; another organisation sees
/// and writes none.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class MessageDatabaseTests(AspireAppFixture fixture)
{
    private const string Pin = "1357";
    private static readonly IPasswordHasher<StaffMember> Hasher = new PasswordHasher<StaffMember>();
    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private sealed record Place(
        Organisation Organisation, Centre Centre, Centre West, Child Maya, Child Leo, StaffMember Grace,
        AlagaUser Ana, AlagaUser Carlos, AlagaUser Daniel, AlagaUser Tunde);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} centre", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        Child Child(string first, string last) => new()
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id,
            FirstName = first, LastName = last, DateOfBirth = new DateOnly(2024, 9, 14), CreatedAtUtc = now,
        };
        AlagaUser User(string displayName) => new()
        {
            Id = Guid.NewGuid(), UserName = $"{Guid.NewGuid():N}@messages.test", Email = $"{Guid.NewGuid():N}@messages.test",
            DisplayName = displayName, CreatedAtUtc = now,
        };
        var grace = new StaffMember
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, FullName = "Grace Mensah",
            Kind = StaffKind.Employee, CreatedAtUtc = now,
        };
        var place = new Place(organisation, centre, west, Child("Maya", "Santos"), Child("Leo", "Okafor"), grace,
            User("Ana Santos"), User("Carlos Santos"), User("Daniel Santos"), User("Tunde Okafor"));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.Users.AddRange(place.Ana, place.Carlos, place.Daniel, place.Tunde);
        db.AddRange(organisation, centre, west, place.Maya, place.Leo, grace);
        // Daniel is Maya's guardian but may not pick her up (a court order): he sees nothing of hers.
        foreach (var (user, child, pickup) in new[]
        {
            (place.Ana, place.Maya, PickupPermission.MayPickUp), (place.Carlos, place.Maya, PickupPermission.MayPickUp),
            (place.Daniel, place.Maya, PickupPermission.MayNotPickUp), (place.Tunde, place.Leo, PickupPermission.MayPickUp),
        })
        {
            var contact = new Contact
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, FullName = user.DisplayName, UserId = user.Id,
                Email = user.Email, CreatedAtUtc = now,
            };
            db.AddRange(contact, new ChildContact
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
        var person = SignedInDatabase.Person(place.Organisation.Id, role, role is Role.Owner or Role.Parent ? null : centreId ?? place.Centre.Id);
        if (userId is { } id)
        {
            var identity = (ClaimsIdentity)person.Identity!;
            identity.RemoveClaim(identity.FindFirst(ClaimTypes.NameIdentifier));
            identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, id.ToString()));
        }
        return person;
    }

    private MessageService MessagesFor(
        ClaimsPrincipal user, IEmailSender? email = null, string? publicBaseUrl = null, ClassroomChanges? changes = null, TabletPushQueue? push = null,
        BothHaveLooked? together = null)
    {
        var database = new SignedInDatabase(fixture, user, together);
        var currentUser = new CurrentUser { User = user };
        var children = new ChildrenService(database, currentUser, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        var family = new FamilyService(database, currentUser, children, Links, TimeProvider.System);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(publicBaseUrl is null ? [] : [new(ScheduledReportSender.PublicBaseUrlSetting, publicBaseUrl)])
            .Build();
        return new MessageService(database, currentUser, TimeProvider.System, family, email ?? new DevelopmentOutbox(), configuration,
            NullLogger<MessageService>.Instance, changes, push);
    }

    private MessageService Parent(Place place, AlagaUser user, ClassroomChanges? changes = null) =>
        MessagesFor(Person(place, Role.Parent, user.Id), changes: changes);

    [Fact]
    public async Task AFamilysMessage_QueuesAPushToTheChildsCentre_AndARefusedOneDoesnt()
    {
        // Milestone 1.7, task 6: the app tablets hear it even when closed or locked (TabletPushDatabaseTests).
        var place = await SavedPlaceAsync("Messages pushed");
        var push = new TabletPushQueue();
        var ana = MessagesFor(Person(place, Role.Parent, place.Ana.Id), push: push);

        Assert.Null(await ana.SendFromFamilyAsync(place.Maya.Id, "Maya has a cough."));
        Assert.NotNull(await ana.SendFromFamilyAsync(place.Leo.Id, "Not my child."));
        Assert.NotNull(await ana.SendFromFamilyAsync(place.Maya.Id, "   "));

        Assert.True(push.Reader.TryRead(out var queued));
        Assert.Equal(new CentrePush(place.Organisation.Id, place.Centre.Id, TabletPushing.FamilyMessage), queued);
        Assert.False(push.Reader.TryRead(out _));
    }

    [Fact]
    public async Task TheFirstTwoMessages_SentAtTheSameMoment_AreInOneConversation()
    {
        var place = await SavedPlaceAsync("Messages together");

        // Neither saves until both have looked, so each finds no conversation yet and starts one.
        var together = new BothHaveLooked();
        var refused = await Task.WhenAll(
            MessagesFor(Person(place, Role.Parent, place.Ana.Id), together: together).SendFromFamilyAsync(place.Maya.Id, "Maya has a cough."),
            MessagesFor(Person(place, Role.Parent, place.Carlos.Id), together: together).SendFromFamilyAsync(place.Maya.Id, "I'll pick Maya up at 4."));

        Assert.All(refused, Assert.Null);
        var conversation = await Parent(place, place.Ana).ForFamilyAsync(place.Maya.Id);
        Assert.Equal(["I'll pick Maya up at 4.", "Maya has a cough."], conversation!.Messages.Select(m => m.Text).Order(StringComparer.Ordinal));
    }

    /// <summary>A director registers a tablet at the centre and sets Grace's PIN; Grace unlocks it.</summary>
    private async Task<ClaimsPrincipal> UnlockedTabletAsync(Place place)
    {
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Test director");
        var tablets = await TabletsForAsync(director);
        var credential = await tablets.RegisterAsync(place.Centre.Id, "Busy Bees tablet");
        await tablets.SetPinAsync(place.Grace.Id, Pin);
        var tablet = (await tablets.IdentifyAsync(credential))!;
        var unlocked = await tablets.UnlockAsync(tablet, place.Grace.Id, Pin);
        Assert.True(unlocked.Succeeded);
        return unlocked.Principal!;
    }

    private async Task<TabletService> TabletsForAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, Hasher, TimeProvider.System);

    private async Task<ServerClassroomStore> TabletStoreAsync(ClaimsPrincipal tablet, DevelopmentOutbox outbox, ClassroomChanges changes)
    {
        var database = new SignedInDatabase(fixture, tablet);
        var currentUser = new CurrentUser { User = tablet };
        return new ServerClassroomStore(
            database, currentUser, new AttendanceService(database, currentUser, TimeProvider.System, changes), await TabletsForAsync(tablet),
            changes, Links, new ReportService(database, currentUser, TimeProvider.System, changes),
            messages: MessagesFor(tablet, outbox, "https://alaga.example", changes));
    }

    [Fact]
    public async Task AFamilysMessages_ShowAsNewOnTheTablet_OpeningMarksThemRead_AndTheReplyIsEmailedToTheGuardians()
    {
        var place = await SavedPlaceAsync("Messages answered");
        var outbox = new DevelopmentOutbox();
        var changes = new ClassroomChanges();
        var store = await TabletStoreAsync(await UnlockedTabletAsync(place), outbox, changes);
        using var told = new SemaphoreSlim(0);
        using var watching = store.WatchChanges(() => { told.Release(); return Task.CompletedTask; });

        Assert.Null(await Parent(place, place.Ana, changes).SendFromFamilyAsync(place.Maya.Id, "  Maya slept badly last night.  "));
        Assert.True(await told.WaitAsync(TimeSpan.FromSeconds(10)), "Open tablets are told when a family writes.");
        Assert.Null(await Parent(place, place.Carlos, changes).SendFromFamilyAsync(place.Maya.Id, "Grandma picks her up at 4."));
        Assert.True(await told.WaitAsync(TimeSpan.FromSeconds(10)));

        var day = await store.LoadDayAsync();
        Assert.Equal(new Dictionary<Guid, int> { [place.Maya.Id] = 2 }, day.UnreadMessages);

        var opened = await store.LoadMessagesAsync(place.Maya.Id);
        Assert.Equal(
            [(true, "Ana Santos", "Maya slept badly last night."), (true, "Carlos Santos", "Grandma picks her up at 4.")],
            opened.Select(m => (m.FromFamily, m.SenderName, m.Text)));
        Assert.Empty((await store.LoadDayAsync()).UnreadMessages);
        Assert.Empty(await store.LoadMessagesAsync(place.Leo.Id));

        Assert.Equal(ClassroomSaveResult.Ok, await store.SendMessageAsync(place.Maya.Id, "She napped well today."));
        var emails = outbox.Newest().Where(e => e.Subject.Contains(place.Centre.Name, StringComparison.Ordinal)).ToList();
        // To Maya's guardians who may see her: not Daniel (court order), not Leo's family.
        Assert.Equal(
            new[] { place.Ana.Email!, place.Carlos.Email! }.Order(StringComparer.Ordinal),
            emails.Select(e => e.To).Order(StringComparer.Ordinal));
        var email = emails[0];
        Assert.Equal($"New message from {place.Centre.Name} about Maya", email.Subject);
        Assert.StartsWith($"Grace Mensah at {place.Centre.Name} wrote about Maya:\n\nShe napped well today.\n\nSent at ", email.Body);
        Assert.EndsWith("To answer, open the conversation in Alaga:", email.Body);
        Assert.Equal($"https://alaga.example/app/family/{place.Maya.Id}/messages", email.Link);

        // Both guardians see the same conversation; each sees their own as "mine".
        var seenByAna = (await Parent(place, place.Ana).ForFamilyAsync(place.Maya.Id))!;
        Assert.Equal("Maya Santos", seenByAna.ChildName);
        Assert.Equal(
            [(true, true, "Ana Santos"), (true, false, "Carlos Santos"), (false, false, "Grace Mensah")],
            seenByAna.Messages.Select(m => (m.FromFamily, m.IsMine, m.SenderName)));
        Assert.Equal(TimeSpan.FromHours(-5), seenByAna.Messages[0].At.Offset); // Toronto in December
        Assert.Equal([false, true, false], (await Parent(place, place.Carlos).ForFamilyAsync(place.Maya.Id))!.Messages.Select(m => m.IsMine));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(1, await db.MessageThreads.CountAsync(t => t.ChildId == place.Maya.Id));
            var reply = await db.Messages.SingleAsync(m => m.Thread.ChildId == place.Maya.Id && !m.FromFamily);
            Assert.Equal(place.Grace.Id, reply.SenderStaffMemberId);
            Assert.NotNull(reply.TabletId);
            Assert.Null(reply.SenderUserId);
            var fromAna = await db.Messages.SingleAsync(m => m.Text == "Maya slept badly last night.");
            Assert.Equal(place.Ana.Id, fromAna.SenderUserId);
        }

        // A new message after the reply is the only one new.
        Assert.Null(await Parent(place, place.Ana).SendFromFamilyAsync(place.Maya.Id, "Thank you!"));
        Assert.Equal(new Dictionary<Guid, int> { [place.Maya.Id] = 1 }, (await store.LoadDayAsync()).UnreadMessages);

        // The office child page reads the same conversation, and opening it marks it read too.
        var director = MessagesFor(SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director"), outbox);
        Assert.Equal(4, (await director.ForCentreAsync(place.Maya.Id))!.Count);
        Assert.Empty((await store.LoadDayAsync()).UnreadMessages);
        Assert.Null(await director.SendFromCentreAsync(place.Maya.Id, "See you tomorrow."));
        Assert.Equal("Dana Director", (await director.ForCentreAsync(place.Maya.Id))![^1].SenderName);
    }

    [Fact]
    public async Task EachGuardian_GetsTheReplyInTheirOwnLanguage()
    {
        // Milestone 4.4, task 3: Carlos chose French; Ana has never chosen, so hers is in English.
        var place = await SavedPlaceAsync("Messages in two languages");
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            (await db.Users.SingleAsync(u => u.Id == place.Carlos.Id)).Language = "fr";
            await db.SaveChangesAsync();
        }
        var outbox = new DevelopmentOutbox();
        var director = MessagesFor(SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director"), outbox, "https://alaga.example");

        Assert.Null(await director.SendFromCentreAsync(place.Maya.Id, "See you tomorrow."));

        var emails = outbox.Newest().Where(e => e.Subject.Contains(place.Centre.Name, StringComparison.Ordinal)).ToDictionary(e => e.To);
        Assert.Equal(2, emails.Count);
        var ana = emails[place.Ana.Email!];
        Assert.Equal($"New message from {place.Centre.Name} about Maya", ana.Subject);
        Assert.StartsWith($"Dana Director at {place.Centre.Name} wrote about Maya:\n\nSee you tomorrow.\n\nSent at ", ana.Body);
        var carlos = emails[place.Carlos.Email!];
        Assert.Equal($"Nouveau message de {place.Centre.Name} au sujet de Maya", carlos.Subject);
        Assert.StartsWith($"Dana Director, de {place.Centre.Name}, a écrit au sujet de Maya :\n\nSee you tomorrow.\n\nEnvoyé à ", carlos.Body);
        Assert.EndsWith("Pour répondre, ouvrez la conversation dans Alaga :", carlos.Body);
        Assert.Equal(ana.Link, carlos.Link);
        // The director's own page stays in English: the French was only for Carlos's email.
        Assert.Equal("en", Languages.Current);
    }

    [Fact]
    public async Task OnlyTheChildsGuardiansAndTheCentresStaff_ReadOrWrite()
    {
        var place = await SavedPlaceAsync("Messages kept");
        Assert.Null(await Parent(place, place.Ana).SendFromFamilyAsync(place.Maya.Id, "Hello"));

        // A guardian who may not pick the child up, and another child's guardian, see and send nothing.
        Assert.Null(await Parent(place, place.Daniel).ForFamilyAsync(place.Maya.Id));
        Assert.Equal(MessageService.CantSee, await Parent(place, place.Daniel).SendFromFamilyAsync(place.Maya.Id, "Hi"));
        Assert.Null(await Parent(place, place.Tunde).ForFamilyAsync(place.Maya.Id));
        Assert.Equal(MessageService.CantSee, await Parent(place, place.Tunde).SendFromFamilyAsync(place.Maya.Id, "Hi"));
        // A parent isn't the centre.
        Assert.Null(await Parent(place, place.Ana).ForCentreAsync(place.Maya.Id));
        Assert.Equal(MessageService.CantSee, await Parent(place, place.Ana).SendFromCentreAsync(place.Maya.Id, "Hi"));
        // An educator at another centre of the same organisation.
        var westEducator = MessagesFor(Person(place, Role.Educator, centreId: place.West.Id));
        Assert.Null(await westEducator.ForCentreAsync(place.Maya.Id));
        Assert.Equal(MessageService.CantSee, await westEducator.SendFromCentreAsync(place.Maya.Id, "Hi"));
        // An educator at the child's centre may.
        Assert.Single((await MessagesFor(Person(place, Role.Educator)).ForCentreAsync(place.Maya.Id))!);

        Assert.Equal("Write a message first.", await Parent(place, place.Ana).SendFromFamilyAsync(place.Maya.Id, "   "));
        Assert.Equal("Write a message first.", await MessagesFor(Person(place, Role.Educator)).SendFromCentreAsync(place.Maya.Id, null));
        Assert.Equal($"The message is too long. Keep it under {Message.MaxTextLength} characters.",
            await Parent(place, place.Ana).SendFromFamilyAsync(place.Maya.Id, new string('a', Message.MaxTextLength + 1)));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(["Hello"], await db.Messages.Where(m => m.Thread.ChildId == place.Maya.Id).Select(m => m.Text).ToListAsync());
    }

    [Fact]
    public async Task AMessage_CantBeChangedOrDeleted_AndIsInTheAuditLog()
    {
        var place = await SavedPlaceAsync("Messages append only");
        Assert.Null(await Parent(place, place.Ana).SendFromFamilyAsync(place.Maya.Id, "As sent"));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var message = await db.Messages.SingleAsync(m => m.Thread.ChildId == place.Maya.Id);
            message.Text = "Changed";
            var changed = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("append-only", changed.InnerException!.Message, StringComparison.OrdinalIgnoreCase);
        }
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            db.Messages.Remove(await db.Messages.SingleAsync(m => m.Thread.ChildId == place.Maya.Id));
            var deleted = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("append-only", deleted.InnerException!.Message, StringComparison.OrdinalIgnoreCase);
        }
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var message = await db.Messages.SingleAsync(m => m.Thread.ChildId == place.Maya.Id);
            Assert.Equal("As sent", message.Text);
            Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "Message" && a.EntityId == message.Id.ToString() && a.Changes.Contains("As sent")));
            Assert.Equal(1, await db.AuditLog.CountAsync(a => a.EntityType == "MessageThread" && a.EntityId == message.ThreadId.ToString()));
        }
    }

    [Fact]
    public async Task AnotherOrganisation_SeesAndWritesNoneOfTheMessages()
    {
        var place = await SavedPlaceAsync("Messages mine");
        var other = await SavedPlaceAsync("Messages theirs");
        Assert.Null(await Parent(place, place.Ana).SendFromFamilyAsync(place.Maya.Id, "Ours"));

        // Their director and their parent, each signed in to their own organisation.
        var theirDirector = MessagesFor(SignedInDatabase.Person(other.Organisation.Id, Role.Director, centreId: null));
        Assert.Null(await theirDirector.ForCentreAsync(place.Maya.Id));
        Assert.Equal(MessageService.CantSee, await theirDirector.SendFromCentreAsync(place.Maya.Id, "Theirs"));
        Assert.Equal(MessageService.CantSee, await Parent(other, other.Ana).SendFromFamilyAsync(place.Maya.Id, "Theirs"));

        await using var theirs = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await theirs.Messages.IgnoreQueryFilters().CountAsync(m => m.OrganisationId == place.Organisation.Id));
        Assert.Equal(0, await theirs.MessageThreads.IgnoreQueryFilters().CountAsync(t => t.OrganisationId == place.Organisation.Id));
        await using (var ours = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var threadId = await ours.MessageThreads.Where(t => t.ChildId == place.Maya.Id).Select(t => t.Id).SingleAsync();
            theirs.Messages.Add(new Message
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, ThreadId = threadId, FromFamily = true,
                SenderName = "Outsider", Text = "Hello", SentAtUtc = DateTimeOffset.UtcNow,
            });
        }
        await Assert.ThrowsAsync<TenantViolationException>(() => theirs.SaveChangesAsync());
    }
}
