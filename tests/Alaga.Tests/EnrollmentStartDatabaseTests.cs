using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Children;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 5: the start date against SQL Server. On the first day of an accepted place,
/// once the forms are signed, the child is in the offered room with the people on the forms as
/// contacts (the family's account linked to its guardian, so the child shows on their pages), the
/// health needs as alerts and the photo answer as consent; not before the first day, nor before
/// signing; once only, even from two servers; a sibling's guardian is one contact; a child already
/// at the centre is linked instead of added again; and an offer can't point at another
/// organisation's child.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EnrollmentStartDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string BaseUri = "https://alaga.example/";

    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    private static readonly PhotoLinks Links = new(new EphemeralDataProtectionProvider(), TimeProvider.System);

    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room);

    /// <summary>An accepted place: the offer, the family's account and their forms.</summary>
    private sealed record Accepted(Guid OfferId, Guid FormId, AlagaUser User, string Email, DateOnly StartDate);

    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);

    /// <summary>Half past midnight at the centre on a day.</summary>
    private static DateTimeOffset EarlyOn(DateOnly day) =>
        TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(0, 30)), Toronto);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var room = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Busy Bees", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, room);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, room);
    }

    private UserManager<AlagaUser> Users() => identity.CreateScope().ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();

    private async Task<EnrollmentFormService> FormsAsync(ClaimsPrincipal? user = null, IEmailSender? email = null) =>
        new(new SignedInDatabase(fixture, user ?? SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user ?? SignedOut },
            TimeProvider.System, Users(), email ?? new DevelopmentOutbox(), NullLogger<EnrollmentFormService>.Instance);

    private async Task<OfferService> OffersAsync(ClaimsPrincipal user, IEmailSender email) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, TimeProvider.System, email,
            await FormsAsync(user, email), NullLogger<OfferService>.Instance);

    private static ClaimsPrincipal Director(Place place) => SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director");

    private static ClaimsPrincipal Parent(Place place, Guid userId, string email, string name) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, email),
            new Claim(AlagaClaims.DisplayName, name),
            new Claim(AlagaClaims.OrganisationId, place.Organisation.Id.ToString()),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.Parent, place.Centre.Id)),
        ],
        authenticationType: "Test"));

    /// <summary>A child born two years before the start, offered a place 30 days from now, which the family accepts.</summary>
    private async Task<Accepted> AcceptedAsync(Place place, string child, string? parentEmail = null, DateOnly? born = null)
    {
        parentEmail ??= $"{child.ToLowerInvariant()}-{Guid.NewGuid():N}@family.example";
        var outbox = new DevelopmentOutbox();
        var start = Today().AddDays(30);
        var inquiries = new InquiryService(new SignedInDatabase(fixture, SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = SignedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        Assert.True((await inquiries.SubmitAsync(place.Centre.Id, new InquiryInput(
            child, "Test", born ?? start.AddMonths(-24), start, CareDays.Monday | CareDays.Thursday, $"{child}'s parent", parentEmail, "416 555 0100", null, Consent: true),
            "192.0.2.30", BaseUri)).Sent);
        Guid inquiryId;
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            inquiryId = await db.Inquiries.Where(i => i.ParentEmail == parentEmail && i.ChildFirstName == child).Select(i => i.Id).SingleAsync();
        }
        Assert.Null(await (await OffersAsync(Director(place), outbox)).OfferAsync(
            new OfferInput(inquiryId, place.Room.Id, start, CareDays.Monday | CareDays.Thursday, Today().AddDays(7)), BaseUri));
        var link = Assert.Single(outbox.Newest(), m => m.To == parentEmail && m.Link!.Contains("/offer/", StringComparison.Ordinal)).Link!;
        Assert.Null(await (await OffersAsync(SignedOut, outbox)).AnswerAsync(link[(link.LastIndexOf('/') + 1)..], OfferAnswer.Accepted, BaseUri));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var form = await db.EnrollmentForms.Include(f => f.PlaceOffer).SingleAsync(f => f.PlaceOffer.InquiryId == inquiryId);
            return new Accepted(form.PlaceOfferId, form.Id, (await Users().FindByEmailAsync(parentEmail))!, parentEmail, start);
        }
    }

    /// <summary>The family fills in and signs the forms: themselves, a grandmother who may pick up, and an uncle who is only an emergency contact.</summary>
    private async Task SignAsync(Place place, Accepted accepted, string signer = "Ana Test")
    {
        var family = await FormsAsync(Parent(place, accepted.User.Id, accepted.Email, signer));
        var view = (await family.LoadAsync(accepted.FormId))!;
        Assert.Empty(await family.SignAsync(accepted.FormId, view.Input with
        {
            ChildPreferredName = "Avie",
            Allergies = "Peanuts",
            AllergyIsSevere = true,
            DietaryNeeds = "No pork",
            HealthNotes = "EpiPen in her bag; call 911 and a guardian.",
            People =
            [
                view.Input.People[0] with { FullName = signer },
                new EnrollmentPerson("Grace Test", "Grandmother", "416 555 0101", "grace-" + accepted.Email, IsGuardian: false, IsEmergencyContact: true, MayPickUp: true),
                new EnrollmentPerson("Tom Test", "Uncle", "416 555 0102", null, IsGuardian: false, IsEmergencyContact: true, MayPickUp: false),
            ],
            PhotosAllowed = true,
            SkinProductsAllowed = false,
        }, signer, confirmed: true));
    }

    private async Task StartDueAsync(DateTimeOffset at) =>
        await EnrollmentStarting.StartDueAsync(await fixture.DatabaseOptionsAsync(), new SettableTime(at), NullLogger.Instance);

    [Fact]
    public async Task OnTheFirstDay_TheChildIsInTheRoom_WithTheirPeople_Alerts_AndPhotoConsent()
    {
        var place = await SavedPlaceAsync("Start day");
        var accepted = await AcceptedAsync(place, "Ava");

        // Unsigned forms wait, even on the first day.
        await StartDueAsync(EarlyOn(accepted.StartDate));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Null((await db.PlaceOffers.SingleAsync(o => o.Id == accepted.OfferId)).ChildId);
            Assert.Equal(0, await db.Children.CountAsync());
        }

        // Signed forms wait until the first day at the centre.
        await SignAsync(place, accepted);
        await StartDueAsync(EarlyOn(accepted.StartDate).AddHours(-1));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(0, await db.Children.CountAsync());
        }

        await StartDueAsync(EarlyOn(accepted.StartDate));
        await StartDueAsync(EarlyOn(accepted.StartDate).AddHours(1));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var child = await db.Children.Include(c => c.HealthAlerts).Include(c => c.Contacts).ThenInclude(l => l.Contact).SingleAsync();
            Assert.Equal(
                ("Ava", "Test", "Avie", accepted.StartDate.AddMonths(-24), (Guid?)place.Room.Id, (DateOnly?)accepted.StartDate, place.Centre.Id),
                (child.FirstName, child.LastName, child.PreferredName, child.DateOfBirth, child.RoomId, child.StartDate, child.CentreId));
            Assert.Equal(child.Id, (await db.PlaceOffers.SingleAsync(o => o.Id == accepted.OfferId)).ChildId);

            var people = child.Contacts.OrderBy(l => l.Contact.FullName).Select(l => (
                l.Contact.FullName, l.Relationship, l.IsGuardian, l.IsEmergencyContact, l.Pickup, l.Contact.UserId)).ToList();
            Assert.Equal(
            [
                ("Ana Test", "Parent", true, false, PickupPermission.MayPickUp, (Guid?)accepted.User.Id),
                ("Grace Test", "Grandmother", false, true, PickupPermission.MayPickUp, (Guid?)null),
                ("Tom Test", "Uncle", false, true, PickupPermission.NotOnPickupList, (Guid?)null),
            ], people);

            var alerts = child.HealthAlerts.OrderBy(a => a.Kind).Select(a => (a.Kind, a.Name, a.IsSevere, a.Instructions)).ToList();
            Assert.Equal(
            [
                (HealthAlertKind.Allergy, "Peanuts", true, "EpiPen in her bag; call 911 and a guardian."),
                (HealthAlertKind.DietaryNeed, "No pork", false, "EpiPen in her bag; call 911 and a guardian."),
            ], alerts);

            var consent = await db.PhotoConsents.SingleAsync(c => c.ChildId == child.Id);
            Assert.Equal((true, "Ana Test, on the enrollment forms", (Guid?)accepted.User.Id), (consent.IsGiven, consent.GivenBy, consent.RecordedByUserId));

            // Audited under the setup, the child and the offer's link alike.
            Assert.Equal(EnrollmentStarting.ActorName, (await db.AuditLog.SingleAsync(e => e.EntityType == "Child" && e.EntityId == child.Id.ToString())).ActorName);
            Assert.Contains(await db.AuditLog.Where(e => e.EntityType == "PlaceOffer" && e.EntityId == accepted.OfferId.ToString()).Select(e => e.ActorName).ToListAsync(),
                a => a == EnrollmentStarting.ActorName);
        }

        // The family sees the child on their pages; the centre sees the place started, counted once in the room.
        var parent = Parent(place, accepted.User.Id, accepted.Email, "Ana Test");
        var database = new SignedInDatabase(fixture, parent);
        var children = new ChildrenService(database, new CurrentUser { User = parent }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        var mine = Assert.Single(await new FamilyService(database, new CurrentUser { User = parent }, children, Links, TimeProvider.System).LoadMyChildrenAsync());
        Assert.Equal(("Avie Test", "Busy Bees"), (mine.DisplayName, mine.RoomName));

        var director = Director(place);
        var row = Assert.Single(await (await FormsAsync(director)).ForCentreAsync(place.Centre.Id));
        Assert.Equal(mine.Id, row.ChildId);
        var room = Assert.Single(await (await OffersAsync(director, new DevelopmentOutbox())).RoomsAsync(place.Centre.Id));
        Assert.Equal(1, room.Taken);

        // The child's page shows the forms: the care days, the skin products answer, and the PDF to managers only.
        var directorChildren = new ChildrenService(new SignedInDatabase(fixture, director), new CurrentUser { User = director }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        var details = (await directorChildren.LoadChildAsync(mine.Id))!;
        Assert.Equal((accepted.FormId, "Ana Test", CareDays.Monday | CareDays.Thursday, (bool?)false, true),
            (details.Enrollment!.FormId, details.Enrollment.SignedByName, details.Enrollment.Days, details.Enrollment.SkinProductsAllowed, details.Enrollment.CanDownload));
        var educator = SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id);
        var educatorChildren = new ChildrenService(new SignedInDatabase(fixture, educator), new CurrentUser { User = educator }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        Assert.False((await educatorChildren.LoadChildAsync(mine.Id))!.Enrollment!.CanDownload);
    }

    [Fact]
    public async Task ASiblingsGuardian_IsOneContact_AndAChildAlreadyAtTheCentre_IsLinkedNotAdded()
    {
        var place = await SavedPlaceAsync("Start siblings");
        var email = $"ana-{Guid.NewGuid():N}@family.example";
        var ava = await AcceptedAsync(place, "Ava", email);
        var ben = await AcceptedAsync(place, "Ben", email, born: Today().AddDays(30).AddMonths(-26));
        Assert.Equal(ava.User.Id, ben.User.Id);
        await SignAsync(place, ava);
        await SignAsync(place, ben);

        // Cleo is already at the centre, added by the director with the same name and date of birth.
        var cleo = await AcceptedAsync(place, "Cleo", born: Today().AddDays(30).AddMonths(-20));
        await SignAsync(place, cleo, "Cleo's parent");
        var existing = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, RoomId = place.Room.Id,
            FirstName = "cleo ", LastName = "TEST", DateOfBirth = cleo.StartDate.AddMonths(-20), CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            db.Children.Add(existing);
            await db.SaveChangesAsync();
        }

        await StartDueAsync(EarlyOn(ava.StartDate));

        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            Assert.Equal(["Ava", "Ben", "cleo "], await db.Children.OrderBy(c => c.FirstName).Select(c => c.FirstName).ToListAsync());
            Assert.Equal(existing.Id, (await db.PlaceOffers.SingleAsync(o => o.Id == cleo.OfferId)).ChildId);
            Assert.Equal(0, await db.ChildContacts.CountAsync(l => l.ChildId == existing.Id));

            // Ana is one contact, the guardian of both, on her account; Grace's email is the same on both forms, so she is one too.
            var ana = await db.Contacts.Include(c => c.Children).SingleAsync(c => c.UserId == ava.User.Id);
            Assert.Equal(2, ana.Children.Count);
            Assert.All(ana.Children, l => Assert.True(l.IsGuardian));
            Assert.Equal(1, await db.Contacts.CountAsync(c => c.FullName == "Grace Test"));
            // Tom has no email, so each form adds him.
            Assert.Equal(2, await db.Contacts.CountAsync(c => c.FullName == "Tom Test"));
        }
    }

    [Fact]
    public async Task TwoServers_StartTheChildOnce()
    {
        var place = await SavedPlaceAsync("Start once");
        var accepted = await AcceptedAsync(place, "Ava");
        await SignAsync(place, accepted);

        var options = await fixture.DatabaseOptionsAsync();
        var scope = new FixedTenantContext(TenantScope.ForOrganisation(place.Organisation.Id));
        var actor = new Alaga.Data.Auditing.FixedAuditActor(null, EnrollmentStarting.ActorName);
        await using var first = new Alaga.Data.AlagaDbContext(options, scope, actor, TimeProvider.System);
        await using var second = new Alaga.Data.AlagaDbContext(options, scope, actor, TimeProvider.System);

        // The second loads the offer before the first saves.
        await second.PlaceOffers.SingleAsync(o => o.Id == accepted.OfferId);
        Assert.True(await EnrollmentStarting.StartAsync(first, accepted.OfferId, DateTimeOffset.UtcNow));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => EnrollmentStarting.StartAsync(second, accepted.OfferId, DateTimeOffset.UtcNow));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.Equal(1, await db.Children.CountAsync());
        Assert.Equal(3, await db.ChildContacts.CountAsync());
        Assert.Equal(1, await db.PhotoConsents.CountAsync());
    }

    [Fact]
    public async Task AnOffer_CantPointAtAnotherOrganisationsChild_AndAnotherOrganisationSeesNothing()
    {
        var place = await SavedPlaceAsync("Start guarded");
        var other = await SavedPlaceAsync("Start elsewhere");
        var accepted = await AcceptedAsync(place, "Ava");
        await SignAsync(place, accepted);
        await StartDueAsync(EarlyOn(accepted.StartDate));

        var stranger = new Child
        {
            Id = Guid.NewGuid(), OrganisationId = other.Organisation.Id, CentreId = other.Centre.Id,
            FirstName = "Zed", LastName = "Other", DateOfBirth = Today().AddYears(-2), CreatedAtUtc = DateTimeOffset.UtcNow,
        };
        await using (var system = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            system.Children.Add(stranger);
            await system.SaveChangesAsync();
            // The key holds the child to the offer's organisation, even for a system job.
            var offer = await system.PlaceOffers.SingleAsync(o => o.Id == accepted.OfferId);
            offer.ChildId = stranger.Id;
            await Assert.ThrowsAsync<DbUpdateException>(() => system.SaveChangesAsync());
        }

        await using var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await outsider.PlaceOffers.CountAsync(o => o.Id == accepted.OfferId));
        Assert.Equal(["Zed"], await outsider.Children.Select(c => c.FirstName).ToListAsync());
        Assert.Equal(0, await outsider.Contacts.CountAsync(c => c.UserId == accepted.User.Id));
    }
}
