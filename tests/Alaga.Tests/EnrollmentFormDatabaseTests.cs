using System.Security.Claims;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 4: the enrollment forms against SQL Server. Accepting a place starts the
/// forms and gives the family an account at the centre, with an email to set a password (or to
/// sign in, for an address that has one); the family saves, then signs, and a PDF of the forms as
/// signed is kept, after which the database refuses changes; the centre's managers see where each
/// family is and get the PDF; no one else sees the forms, and another organisation sees nothing.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EnrollmentFormDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string BaseUri = "https://alaga.example/";

    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room);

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

    /// <summary>The family's account, signed in to the centre's organisation as a parent.</summary>
    private static ClaimsPrincipal Parent(Place place, Guid userId, string email, string name) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, email),
            new Claim(AlagaClaims.DisplayName, name),
            new Claim(AlagaClaims.OrganisationId, place.Organisation.Id.ToString()),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(Role.Parent, place.Centre.Id)),
        ],
        authenticationType: "Test"));

    /// <summary>A child on the waitlist who is offered a place and whose family accepts it; returns the parent's email.</summary>
    private async Task<string> AcceptedAsync(Place place, string child, DevelopmentOutbox outbox)
    {
        var parentEmail = $"{child.ToLowerInvariant()}-{Guid.NewGuid():N}@family.example";
        var form = new InquiryService(new SignedInDatabase(fixture, SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = SignedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var start = DateOnly.FromDateTime(DateTime.Today).AddMonths(2);
        Assert.True((await form.SubmitAsync(place.Centre.Id, new InquiryInput(
            child, "Test", start.AddMonths(-24), start, CareDays.Weekdays, $"{child}'s parent", parentEmail, "416 555 0100", null, Consent: true),
            "192.0.2.20", BaseUri)).Sent);
        Guid inquiryId;
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            inquiryId = await db.Inquiries.Where(i => i.ParentEmail == parentEmail).Select(i => i.Id).SingleAsync();
        }
        var offers = await OffersAsync(Director(place), outbox);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
        Assert.Null(await offers.OfferAsync(new OfferInput(inquiryId, place.Room.Id, today.AddDays(30), CareDays.Weekdays, today.AddDays(7)), BaseUri));
        var link = Assert.Single(outbox.Newest(), m => m.To == parentEmail && m.Link!.Contains("/offer/", StringComparison.Ordinal)).Link!;
        Assert.Null(await (await OffersAsync(SignedOut, outbox)).AnswerAsync(link[(link.LastIndexOf('/') + 1)..], OfferAnswer.Accepted, BaseUri));
        return parentEmail;
    }

    private static EnrollmentFormInput Complete(EnrollmentFormInput started) => started with
    {
        ChildPreferredName = "Avie",
        Allergies = "Peanuts",
        AllergyIsSevere = true,
        HealthNotes = "EpiPen in her bag; call 911 and a guardian.",
        People =
        [
            started.People[0],
            new EnrollmentPerson("Grace Test", "Grandmother", "416 555 0101", null, IsGuardian: false, IsEmergencyContact: true, MayPickUp: true),
        ],
        PhotosAllowed = true,
        SkinProductsAllowed = false,
    };

    [Fact]
    public async Task AcceptingAPlace_StartsTheForms_AndGivesTheFamilyAnAccount()
    {
        var place = await SavedPlaceAsync("Forms started");
        var outbox = new DevelopmentOutbox();
        var parentEmail = await AcceptedAsync(place, "Ava", outbox);

        var user = await Users().FindByEmailAsync(parentEmail);
        Assert.NotNull(user);
        Assert.False(user.EmailConfirmed);
        Assert.Equal("Ava's parent", user.DisplayName);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        Assert.True(await db.RoleAssignments.AnyAsync(r => r.UserId == user.Id && r.Role == Role.Parent && r.CentreId == place.Centre.Id));
        var form = await db.EnrollmentForms.SingleAsync(f => f.UserId == user.Id);
        Assert.Equal(("Ava", "Test", place.Centre.Id), (form.ChildFirstName, form.ChildLastName, form.CentreId));
        var parent = Assert.Single(EnrollmentFormRules.Deserialize(form.PeopleJson));
        Assert.Equal(new EnrollmentPerson("Ava's parent", "Parent", "416 555 0100", parentEmail, true, false, true), parent);
        Assert.Equal(OfferService.ActorName, (await db.AuditLog.SingleAsync(e => e.EntityType == "EnrollmentForm" && e.EntityId == form.Id.ToString())).ActorName);

        // The email lets them choose a password and goes on to the forms.
        var email = Assert.Single(outbox.Newest(), m => m.To == parentEmail && m.Subject.StartsWith("Next:", StringComparison.Ordinal));
        Assert.Equal($"Next: Ava's enrollment forms for {place.Centre.Name}", email.Subject);
        Assert.StartsWith($"{BaseUri}accept-invitation?email=", email.Link);
        Assert.EndsWith($"&returnUrl={Uri.EscapeDataString(EnrollmentFormService.FormPath(form.Id))}", email.Link);

        // Starting again changes nothing.
        await (await FormsAsync()).StartAsync(form.PlaceOfferId, BaseUri, OfferService.ActorName);
        Assert.Equal(1, await db.EnrollmentForms.CountAsync(f => f.PlaceOfferId == form.PlaceOfferId));
    }

    [Fact]
    public async Task AFamilyWithAnAccount_IsToldToSignIn()
    {
        var place = await SavedPlaceAsync("Forms signed in");
        var email = $"ben-{Guid.NewGuid():N}@family.example";
        var created = await Users().CreateAsync(new AlagaUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = "Ben's parent", CreatedAtUtc = DateTimeOffset.UtcNow });
        Assert.True(created.Succeeded);

        // The inquiry uses the same address the account has.
        var outbox = new DevelopmentOutbox();
        var form = new InquiryService(new SignedInDatabase(fixture, SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = SignedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var start = DateOnly.FromDateTime(DateTime.Today).AddMonths(2);
        Assert.True((await form.SubmitAsync(place.Centre.Id, new InquiryInput(
            "Ben", "Test", start.AddMonths(-24), start, CareDays.Weekdays, "Ben's parent", email, null, null, Consent: true), "192.0.2.21", BaseUri)).Sent);
        Guid inquiryId;
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            inquiryId = await db.Inquiries.Where(i => i.ParentEmail == email).Select(i => i.Id).SingleAsync();
        }
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);
        Assert.Null(await (await OffersAsync(Director(place), outbox)).OfferAsync(new OfferInput(inquiryId, place.Room.Id, today.AddDays(30), CareDays.Weekdays, today.AddDays(7)), BaseUri));
        var link = Assert.Single(outbox.Newest(), m => m.To == email).Link!;
        Assert.Null(await (await OffersAsync(SignedOut, outbox)).AnswerAsync(link[(link.LastIndexOf('/') + 1)..], OfferAnswer.Accepted, BaseUri));

        var next = Assert.Single(outbox.Newest(), m => m.To == email && m.Subject.StartsWith("Next:", StringComparison.Ordinal));
        Assert.StartsWith($"{BaseUri}app/family/enrollment/", next.Link);
        Assert.Single(Users().Users.Where(u => u.Email == email));
    }

    [Fact]
    public async Task TheFamilySaves_ThenSigns_AndTheSignedFormsStayAsSigned()
    {
        var place = await SavedPlaceAsync("Forms signed");
        var outbox = new DevelopmentOutbox();
        var parentEmail = await AcceptedAsync(place, "Ava", outbox);
        var user = (await Users().FindByEmailAsync(parentEmail))!;
        var family = await FormsAsync(Parent(place, user.Id, parentEmail, "Ava's parent"));

        var mine = Assert.Single(await family.MineAsync());
        Assert.Equal(("Ava Test", place.Centre.Name, false), (mine.ChildName, mine.CentreName, mine.Signed));
        var view = (await family.LoadAsync(mine.Id))!;
        Assert.Equal(("Busy Bees", CareDays.Weekdays), (view.RoomName, view.Days));

        // A draft keeps what is there; signing asks for the rest.
        Assert.Empty(await family.SaveAsync(mine.Id, view.Input with { ChildPreferredName = "Avie" }));
        Assert.Equal("Avie", (await family.LoadAsync(mine.Id))!.Input.ChildPreferredName);
        var refused = await family.SignAsync(mine.Id, view.Input, "", confirmed: false);
        Assert.Equal(
        [
            "Name at least one emergency contact.",
            "Answer whether the centre may take photos of your child.",
            "Answer whether staff may put sunscreen and other skin products on your child.",
            "Type your full name to sign.",
            "Tick the box to confirm the forms are correct.",
        ], refused);

        Assert.Empty(await family.SignAsync(mine.Id, Complete(view.Input), " Ava's parent ", confirmed: true));

        var signed = (await family.LoadAsync(mine.Id))!;
        Assert.Equal("Ava's parent", signed.SignedByName);
        Assert.NotNull(signed.SignedAt);
        Assert.Equal([EnrollmentFormService.SignedAlready], await family.SaveAsync(mine.Id, signed.Input));
        Assert.True((await family.MineAsync()).Single().Signed);

        // The PDF says what was signed, and the centre gets the same file.
        var pdf = (await family.FamilyPdfAsync(mine.Id))!;
        Assert.Equal("Enrollment forms Ava Test.pdf", pdf.FileName);
        string text;
        using (var document = PdfDocument.Open(pdf.Content))
        {
            text = string.Join(" ", document.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
        }
        foreach (var expected in new[] { "Enrollment", "Avie", "Peanuts", "severe", "Grace", "Grandmother", "Busy", "Bees", parentEmail })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        var director = await FormsAsync(Director(place));
        Assert.Equal(pdf.Content, (await director.CentrePdfAsync(mine.Id))!.Content);
        var row = Assert.Single(await director.ForCentreAsync(place.Centre.Id));
        Assert.Equal(("Ava Test", "Busy Bees", "Ava's parent", false), (row.ChildName, row.RoomName, row.SignedByName, row.AccountReady));

        // The database itself keeps signed forms as they are.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var error = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE EnrollmentForms SET Allergies = NULL WHERE Id = {mine.Id}"));
        Assert.Equal(51000, error.Number);
        var actors = await db.AuditLog.Where(e => e.EntityType == "EnrollmentForm" && e.EntityId == mine.Id.ToString() && e.Action == AuditAction.Modified)
            .Select(e => e.ActorName).ToListAsync();
        Assert.Equal(["Ava's parent", "Ava's parent"], actors);
    }

    [Fact]
    public async Task OnlyTheFamily_AndTheCentresManagers_SeeTheForms_AndAnotherOrganisationSeesNothing()
    {
        var place = await SavedPlaceAsync("Forms guarded");
        var other = await SavedPlaceAsync("Forms elsewhere");
        var outbox = new DevelopmentOutbox();
        var parentEmail = await AcceptedAsync(place, "Ava", outbox);
        var user = (await Users().FindByEmailAsync(parentEmail))!;
        var family = await FormsAsync(Parent(place, user.Id, parentEmail, "Ava's parent"));
        var formId = Assert.Single(await family.MineAsync()).Id;
        var view = (await family.LoadAsync(formId))!;
        Assert.Empty(await family.SignAsync(formId, Complete(view.Input), "Ava's parent", confirmed: true));

        // Another parent at the same centre, and an educator: nothing.
        var otherParent = await FormsAsync(Parent(place, Guid.NewGuid(), "someone@family.example", "Someone"));
        Assert.Empty(await otherParent.MineAsync());
        Assert.Null(await otherParent.LoadAsync(formId));
        Assert.Equal([EnrollmentFormService.NotYours], await otherParent.SaveAsync(formId, view.Input));
        Assert.Null(await otherParent.FamilyPdfAsync(formId));
        Assert.Null(await otherParent.CentrePdfAsync(formId));
        var educator = await FormsAsync(SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id));
        Assert.Null(await educator.CentrePdfAsync(formId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => educator.ForCentreAsync(place.Centre.Id));

        // Another organisation's director, even with the IDs: nothing, by row-level security.
        var outsider = await FormsAsync(Director(other));
        Assert.Empty(await outsider.ForCentreAsync(place.Centre.Id));
        Assert.Null(await outsider.CentrePdfAsync(formId));
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id));
        Assert.Equal(0, await db.EnrollmentForms.CountAsync(f => f.Id == formId));
    }
}
