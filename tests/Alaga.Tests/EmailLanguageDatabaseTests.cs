using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 4.4, task 3: emails in the recipient's language, against SQL Server. A family who
/// sends the inquiry form in French has the language kept on the inquiry; the director, working in
/// English, offers a place and the offer goes out in French; on acceptance the family's new
/// account starts in French and the forms email is in French. The inquiry's language can only be
/// English or French. (Two guardians in two languages: MessageDatabaseTests.)
/// </summary>
[Collection(AspireAppCollection.Name)]
public class EmailLanguageDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private const string BaseUri = "https://alaga.example/";

    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private sealed record Place(Organisation Organisation, Centre Centre, Room Room);

    private static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Toronto).DateTime);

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

    private async Task<InquiryService> InquiriesAsync(IEmailSender email) =>
        new(new SignedInDatabase(fixture, SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = SignedOut },
            TimeProvider.System, email, new InquiryLimiter(), NullLogger<InquiryService>.Instance);

    private async Task<EnrollmentFormService> FormsAsync(ClaimsPrincipal user, IEmailSender email) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user },
            TimeProvider.System, Users(), email, NullLogger<EnrollmentFormService>.Instance);

    private async Task<OfferService> OffersAsync(ClaimsPrincipal user, IEmailSender email) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, TimeProvider.System, email,
            await FormsAsync(user, email), NullLogger<OfferService>.Instance);

    /// <summary>Runs <paramref name="work"/> as a request whose page is in <paramref name="culture"/>.</summary>
    private static async Task<T> InCultureAsync<T>(string culture, Func<Task<T>> work)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            return await work();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    private InquiryInput Input(string child, string email, DateOnly start) =>
        new(child, "Gagnon", start.AddMonths(-24), start, CareDays.Monday | CareDays.Thursday, "Chloé Gagnon", email, null, null, Consent: true);

    [Fact]
    public async Task AFamilyWhoAskedInFrench_GetsTheOfferAndTheFormsInFrench_AndTheirAccountStartsInFrench()
    {
        var place = await SavedPlaceAsync("Languages followed");
        var start = Today().AddDays(30);
        var french = $"chloe-{Guid.NewGuid():N}@famille.example";
        var english = $"emma-{Guid.NewGuid():N}@family.example";
        var outbox = new DevelopmentOutbox();
        var inquiries = await InquiriesAsync(outbox);

        Assert.True((await InCultureAsync("fr-CA", () => inquiries.SubmitAsync(place.Centre.Id, Input("Léa", french, start), "192.0.2.40", BaseUri))).Sent);
        Assert.True((await InCultureAsync("en", () => inquiries.SubmitAsync(place.Centre.Id, Input("Emma", english, start), "192.0.2.41", BaseUri))).Sent);

        // The confirmations, each in the language of the form.
        Assert.Equal($"Votre demande à {place.Centre.Name}", Assert.Single(outbox.Newest(), m => m.To == french).Subject);
        Assert.Equal($"Your inquiry to {place.Centre.Name}", Assert.Single(outbox.Newest(), m => m.To == english).Subject);

        Dictionary<string, Inquiry> kept;
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            kept = await db.Inquiries.Where(i => i.CentreId == place.Centre.Id).ToDictionaryAsync(i => i.ParentEmail);
        }
        Assert.Equal((Languages.French, Languages.English), (kept[french].Language, kept[english].Language));

        // The director works in English; each offer goes out in the family's language.
        var director = SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, "Dana Director");
        foreach (var inquiry in kept.Values)
        {
            Assert.Null(await InCultureAsync("en", async () => await (await OffersAsync(director, outbox)).OfferAsync(
                new OfferInput(inquiry.Id, place.Room.Id, start, CareDays.Monday | CareDays.Thursday, Today().AddDays(7)), BaseUri)));
        }
        var offerFr = Assert.Single(outbox.Newest(), m => m.To == french && m.Link!.Contains("/offer/", StringComparison.Ordinal));
        var offerEn = Assert.Single(outbox.Newest(), m => m.To == english && m.Link!.Contains("/offer/", StringComparison.Ordinal));
        Assert.Equal($"Une place pour Léa à {place.Centre.Name}", offerFr.Subject);
        Assert.Contains("Busy Bees", offerFr.Body, StringComparison.Ordinal);
        Assert.Equal($"A place for Emma at {place.Centre.Name}", offerEn.Subject);

        // The family accepts from the link (signed out, in English on this device): the new account
        // starts in the inquiry's language, and so does the forms email.
        foreach (var offer in new[] { offerFr, offerEn })
        {
            Assert.Null(await InCultureAsync("en", async () => await (await OffersAsync(SignedOut, outbox)).AnswerAsync(
                offer.Link![(offer.Link!.LastIndexOf('/') + 1)..], OfferAnswer.Accepted, BaseUri)));
        }
        Assert.Equal(Languages.French, (await Users().FindByEmailAsync(french))!.Language);
        Assert.Equal(Languages.English, (await Users().FindByEmailAsync(english))!.Language);
        Assert.Equal("Prochaine étape : les formulaires d'inscription de Léa pour " + place.Centre.Name,
            Assert.Single(outbox.Newest(), m => m.To == french && m.Subject.StartsWith("Prochaine", StringComparison.Ordinal)).Subject);
        Assert.Single(outbox.Newest(), m => m.To == english && m.Subject == $"Next: Emma's enrollment forms for {place.Centre.Name}");
    }

    [Fact]
    public async Task AnInquirysLanguage_IsEnglishOrFrench_AndNothingElse()
    {
        var place = await SavedPlaceAsync("Languages checked");
        var email = $"lang-{Guid.NewGuid():N}@family.example";
        Assert.True((await (await InquiriesAsync(new DevelopmentOutbox())).SubmitAsync(place.Centre.Id, Input("Noé", email, Today().AddDays(30)), "192.0.2.42", BaseUri)).Sent);

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var inquiry = await db.Inquiries.SingleAsync(i => i.ParentEmail == email);
        inquiry.Language = "es";
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_Inquiries_Language", error.InnerException?.Message, StringComparison.Ordinal);
    }
}
