using System.Security.Claims;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Email;
using Alaga.Web.Enrollment;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Alaga.Tests;

/// <summary>
/// Milestone 2.5, task 3: offers of a place against SQL Server. The director offers a waiting child
/// a room; the family's email links to the offer, which they accept or decline signed out; an
/// accepted place takes the child off the waitlist and counts against the room's licensed capacity;
/// an offer lapses after its answer-by day, and a withdrawn one can't be answered; every step is
/// audited; only the centre's managers offer places, and another organisation sees no offers.
/// </summary>
[Collection(AspireAppCollection.Name)]
public class OfferDatabaseTests(AspireAppFixture fixture) : IAsyncLifetime
{
    private ServiceProvider identity = null!;

    public async Task InitializeAsync() => identity = await TestAccounts.ServicesAsync(fixture);

    public async Task DisposeAsync() => await identity.DisposeAsync();

    private const string BaseUri = "https://alaga.example/";

    private static readonly ClaimsPrincipal SignedOut = new(new ClaimsIdentity());

    /// <summary>A clock the test sets.</summary>
    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>An email sender whose server is down.</summary>
    private sealed class BrokenSender : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Mail server unavailable");
    }

    private sealed record Place(Organisation Organisation, Centre Centre, Centre West, Room Toddlers, Room Small, Room WestRoom);

    private static DateOnly TodayInToronto(TimeProvider time) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("America/Toronto")).DateTime);

    private async Task<Place> SavedPlaceAsync(string name)
    {
        var now = DateTimeOffset.UtcNow;
        var organisation = new Organisation { Id = Guid.NewGuid(), Name = name, CreatedAtUtc = now };
        var centre = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} main", CreatedAtUtc = now };
        var west = new Centre { Id = Guid.NewGuid(), OrganisationId = organisation.Id, Name = $"{name} west", CreatedAtUtc = now };
        var toddlers = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Toddler room", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 15, CreatedAtUtc = now };
        var small = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, Name = "Small room", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 2, CreatedAtUtc = now };
        var westRoom = new Room { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = west.Id, Name = "West room", AgeGroup = AgeGroup.Toddler, LicensedCapacity = 10, CreatedAtUtc = now };
        // One child already in the small room: one place left.
        var child = new Child { Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = centre.Id, RoomId = small.Id, FirstName = "Already", LastName = "Here", DateOfBirth = DateOnly.FromDateTime(DateTime.Today).AddYears(-2), CreatedAtUtc = now };
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        db.AddRange(organisation, centre, west, toddlers, small, westRoom, child);
        await db.SaveChangesAsync();
        return new Place(organisation, centre, west, toddlers, small, westRoom);
    }

    private async Task<OfferService> OffersAsync(ClaimsPrincipal? user = null, IEmailSender? email = null, TimeProvider? time = null)
    {
        var current = new CurrentUser { User = user ?? SignedOut };
        var options = await fixture.DatabaseOptionsAsync();
        var mail = email ?? new DevelopmentOutbox();
        var forms = new EnrollmentFormService(new SignedInDatabase(fixture, user ?? SignedOut), options, current, time ?? TimeProvider.System,
            identity.CreateScope().ServiceProvider.GetRequiredService<UserManager<AlagaUser>>(), mail, NullLogger<EnrollmentFormService>.Instance);
        return new(new SignedInDatabase(fixture, user ?? SignedOut), options, current, time ?? TimeProvider.System, mail, forms, NullLogger<OfferService>.Instance);
    }

    private async Task<WaitlistService> WaitlistAsync(ClaimsPrincipal user) =>
        new(new SignedInDatabase(fixture, user), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = user }, TimeProvider.System);

    private static ClaimsPrincipal Director(Place place, string name = "Dana Director") =>
        SignedInDatabase.Person(place.Organisation.Id, Role.Director, centreId: null, name);

    /// <summary>A waiting child at a centre, from the inquiry form.</summary>
    private async Task<Guid> WaitingAsync(Guid centreId, string child)
    {
        var form = new InquiryService(new SignedInDatabase(fixture, SignedOut), await fixture.DatabaseOptionsAsync(), new CurrentUser { User = SignedOut },
            TimeProvider.System, new DevelopmentOutbox(), new InquiryLimiter(), NullLogger<InquiryService>.Instance);
        var start = DateOnly.FromDateTime(DateTime.Today).AddMonths(3);
        var result = await form.SubmitAsync(centreId, new InquiryInput(
            child, "Test", start.AddMonths(-24), start, CareDays.Monday | CareDays.Wednesday, $"{child}'s parent", $"{child.ToLowerInvariant()}@family.example",
            null, null, Consent: true), "192.0.2.1", BaseUri);
        Assert.True(result.Sent);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        return await db.Inquiries.Where(i => i.CentreId == centreId && i.ChildFirstName == child).Select(i => i.Id).SingleAsync();
    }

    private static OfferInput Input(Guid inquiryId, Room room, DateOnly today) =>
        new(inquiryId, room.Id, today.AddDays(30), CareDays.Monday | CareDays.Wednesday, today.AddDays(7));

    private static string TokenIn(DevelopmentOutbox outbox, string to)
    {
        var link = Assert.Single(outbox.Newest(), m => m.To == to && m.Link?.Contains("/offer/", StringComparison.Ordinal) == true).Link!;
        Assert.StartsWith($"{BaseUri}offer/", link);
        return link[(link.LastIndexOf('/') + 1)..];
    }

    [Fact]
    public async Task AFamilyAccepts_OnTheirLink_AndTheChildLeavesTheWaitlist_AndTakesAPlace()
    {
        var place = await SavedPlaceAsync("Offer accepted");
        var ava = await WaitingAsync(place.Centre.Id, "Ava");
        var outbox = new DevelopmentOutbox();
        var director = await OffersAsync(Director(place), outbox);
        var today = TodayInToronto(TimeProvider.System);

        Assert.Null(await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));

        var email = Assert.Single(outbox.Newest());
        Assert.Equal(("ava@family.example", $"A place for Ava at {place.Centre.Name}"), (email.To, email.Subject));
        Assert.Contains("Toddler room", email.Body, StringComparison.Ordinal);
        var token = TokenIn(outbox, "ava@family.example");
        var family = await OffersAsync();
        Assert.Equal(new FamilyOffer(place.Centre.Name, "Ava", "Toddler room", today.AddDays(30), CareDays.Monday | CareDays.Wednesday, today.AddDays(7), OfferState.Open),
            await family.FamilyOfferAsync(token));
        Assert.Null(await family.FamilyOfferAsync(WaitlistLinks.Create().Token));
        var room = (await director.RoomsAsync(place.Centre.Id)).Single(r => r.Id == place.Toddlers.Id);
        Assert.Equal(1, room.Taken); // Promised while open.

        Assert.Null(await family.AnswerAsync(token, OfferAnswer.Accepted, BaseUri));

        Assert.Equal(OfferState.Accepted, (await family.FamilyOfferAsync(token))!.State);
        Assert.Equal(OfferService.NotOpen, await family.AnswerAsync(token, OfferAnswer.Declined, BaseUri));
        Assert.Equal(OfferState.Accepted, Assert.Single(await director.OffersAsync(place.Centre.Id)).State);
        Assert.Equal(1, (await director.RoomsAsync(place.Centre.Id)).Single(r => r.Id == place.Toddlers.Id).Taken); // Taken once accepted.
        var waitlist = await (await WaitlistAsync(Director(place))).LoadAsync(place.Centre.Id);
        Assert.Empty(waitlist.Groups);
        var closed = Assert.Single(waitlist.Closed);
        Assert.Equal(($"Accepted a place in Toddler room from {today.AddDays(30).ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-CA"))}", "Ava's parent"),
            (closed.Reason, closed.ClosedBy));
        Assert.Equal(WaitlistService.AcceptedPlace, await (await WaitlistAsync(Director(place))).ReopenAsync(ava));
        Assert.Equal("That child is no longer on the waitlist.", await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        var offerId = (await db.PlaceOffers.SingleAsync(o => o.InquiryId == ava)).Id.ToString();
        var actors = await db.AuditLog.Where(e => e.EntityType == "PlaceOffer" && e.EntityId == offerId).OrderBy(e => e.Id)
            .Select(e => new { e.Action, e.ActorName }).ToListAsync();
        Assert.Equal([(AuditAction.Added, "Dana Director"), (AuditAction.Modified, OfferService.ActorName)], actors.Select(a => (a.Action, a.ActorName)));
        Assert.True(await db.AuditLog.AnyAsync(e => e.EntityType == "Inquiry" && e.EntityId == ava.ToString() && e.ActorName == OfferService.ActorName));
    }

    [Fact]
    public async Task AFamilyThatDeclines_StaysOnTheWaitlist_OrLeavesIt_AsTheyChoose()
    {
        var place = await SavedPlaceAsync("Offer declined");
        var ava = await WaitingAsync(place.Centre.Id, "Ava");
        var ben = await WaitingAsync(place.Centre.Id, "Ben");
        var outbox = new DevelopmentOutbox();
        var director = await OffersAsync(Director(place), outbox);
        var family = await OffersAsync();
        var today = TodayInToronto(TimeProvider.System);

        Assert.Null(await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));
        Assert.Null(await family.AnswerAsync(TokenIn(outbox, "ava@family.example"), OfferAnswer.Declined, BaseUri));
        Assert.Null(await director.OfferAsync(Input(ben, place.Toddlers, today), BaseUri));
        Assert.Null(await family.AnswerAsync(TokenIn(outbox, "ben@family.example"), OfferAnswer.DeclinedAndLeft, BaseUri));

        var waitlist = await (await WaitlistAsync(Director(place))).LoadAsync(place.Centre.Id);
        Assert.Equal(["Ava Test"], waitlist.Groups.SelectMany(g => g.Entries).Select(e => e.ChildName));
        Assert.Equal(("Ben Test", "Declined a place and asked to come off the waitlist"), (waitlist.Closed.Single().ChildName, waitlist.Closed.Single().Reason));
        Assert.Equal(0, (await director.RoomsAsync(place.Centre.Id)).Single(r => r.Id == place.Toddlers.Id).Taken);

        // Ava, still waiting, can be offered a place again.
        Assert.Null(await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));
        Assert.Equal([OfferState.Open, OfferState.DeclinedAndLeft, OfferState.Declined], (await director.OffersAsync(place.Centre.Id)).Select(o => o.State));
    }

    [Fact]
    public async Task AnOffer_IsRefused_WhenItCantStand()
    {
        var place = await SavedPlaceAsync("Offer refused");
        var ava = await WaitingAsync(place.Centre.Id, "Ava");
        var ben = await WaitingAsync(place.Centre.Id, "Ben");
        var cal = await WaitingAsync(place.Centre.Id, "Cal");
        var outbox = new DevelopmentOutbox();
        var director = await OffersAsync(Director(place), outbox);
        var today = TodayInToronto(TimeProvider.System);

        Assert.Equal("Choose the room.", await director.OfferAsync(Input(ava, place.Toddlers, today) with { RoomId = null }, BaseUri));
        Assert.Equal("Choose one of this centre's rooms.", await director.OfferAsync(Input(ava, place.WestRoom, today), BaseUri));
        Assert.Equal(WaitlistService.NotFound, await director.OfferAsync(Input(Guid.NewGuid(), place.Toddlers, today), BaseUri));

        // The small room has one child and two places: one offer fills it.
        Assert.Null(await director.OfferAsync(Input(ava, place.Small, today), BaseUri));
        Assert.Equal($"Small room is full: its 2 licensed places are taken by its children and the places offered in it.",
            await director.OfferAsync(Input(ben, place.Small, today), BaseUri));
        Assert.Equal("This child already has an offer waiting for an answer. Withdraw it first to offer another.",
            await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));

        // Withdrawn: the family's link can't answer it, the room's place is free again, and Ava can have another offer.
        var avaOffer = Assert.Single(await director.OffersAsync(place.Centre.Id));
        Assert.Null(await director.WithdrawAsync(avaOffer.Id));
        Assert.Equal("Only an offer waiting for an answer can be withdrawn.", await director.WithdrawAsync(avaOffer.Id));
        var family = await OffersAsync();
        var avaToken = TokenIn(outbox, "ava@family.example");
        Assert.Equal(OfferState.Withdrawn, (await family.FamilyOfferAsync(avaToken))!.State);
        Assert.Equal(OfferService.NotOpen, await family.AnswerAsync(avaToken, OfferAnswer.Accepted, BaseUri));
        Assert.Null(await director.OfferAsync(Input(ben, place.Small, today), BaseUri));

        // A child taken off the waitlist: an open offer can't be answered, and no new offer can be made.
        Assert.Null(await (await WaitlistAsync(Director(place))).CloseAsync(ben, "Moved away"));
        Assert.Equal(OfferService.NotOpen, await family.AnswerAsync(TokenIn(outbox, "ben@family.example"), OfferAnswer.Accepted, BaseUri));
        Assert.Equal("That child is no longer on the waitlist.", await director.OfferAsync(Input(ben, place.Toddlers, today), BaseUri));

        // The email doesn't go out: the offer is withdrawn, so no one waits on an answer that can't come.
        var broken = await OffersAsync(Director(place), new BrokenSender());
        Assert.Equal("The email to the family didn't go out, so the offer was withdrawn. Try again later.",
            await broken.OfferAsync(Input(cal, place.Toddlers, today), BaseUri));
        Assert.Equal(OfferState.Withdrawn, (await director.OffersAsync(place.Centre.Id)).First(o => o.InquiryId == cal).State);
    }

    [Fact]
    public async Task AnOfferNotAnswered_LapsesAfterItsAnswerByDay()
    {
        var place = await SavedPlaceAsync("Offer lapsed");
        var ava = await WaitingAsync(place.Centre.Id, "Ava");
        var outbox = new DevelopmentOutbox();
        var clock = new SettableTime(DateTimeOffset.UtcNow);
        var director = await OffersAsync(Director(place), outbox, clock);
        var today = TodayInToronto(clock);
        Assert.Null(await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));
        var token = TokenIn(outbox, "ava@family.example");

        // The last day to answer, then the day after it.
        clock.Now = clock.Now.AddDays(7);
        var family = await OffersAsync(time: clock);
        Assert.Equal(OfferState.Open, (await family.FamilyOfferAsync(token))!.State);
        clock.Now = clock.Now.AddDays(1);
        Assert.Equal(OfferState.Lapsed, (await family.FamilyOfferAsync(token))!.State);
        Assert.Equal(OfferService.NotOpen, await family.AnswerAsync(token, OfferAnswer.Accepted, BaseUri));
        Assert.Equal(OfferState.Lapsed, Assert.Single(await director.OffersAsync(place.Centre.Id)).State);
        Assert.Equal(0, (await director.RoomsAsync(place.Centre.Id)).Single(r => r.Id == place.Toddlers.Id).Taken);

        // Ava is still waiting, and can be offered a place again.
        Assert.Null(await director.OfferAsync(Input(ava, place.Toddlers, TodayInToronto(clock)), BaseUri));
    }

    [Fact]
    public async Task OnlyTheCentresManagers_OfferPlaces_AndAnotherOrganisationSeesNoOffers()
    {
        var place = await SavedPlaceAsync("Offer guarded");
        var other = await SavedPlaceAsync("Offer elsewhere");
        var ava = await WaitingAsync(place.Centre.Id, "Ava");
        var today = TodayInToronto(TimeProvider.System);
        var director = await OffersAsync(Director(place));
        Assert.Null(await director.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));
        var offer = Assert.Single(await director.OffersAsync(place.Centre.Id));

        foreach (var person in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id, "West director"),
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Centre.Id),
        })
        {
            var service = await OffersAsync(person);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.OffersAsync(place.Centre.Id));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.RoomsAsync(place.Centre.Id));
            Assert.Equal(OfferService.NotAllowed, await service.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));
            Assert.Equal(OfferService.NotAllowed, await service.WithdrawAsync(offer.Id));
        }

        // Another organisation's director, even with the IDs: nothing, by row-level security.
        var outsider = await OffersAsync(Director(other, "Other director"));
        Assert.Empty(await outsider.OffersAsync(place.Centre.Id));
        Assert.Empty(await outsider.RoomsAsync(place.Centre.Id));
        Assert.Equal(WaitlistService.NotFound, await outsider.OfferAsync(Input(ava, place.Toddlers, today), BaseUri));
        Assert.Equal("That offer isn't there any more. Reload the page.", await outsider.WithdrawAsync(offer.Id));
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id)))
        {
            Assert.Equal(0, await db.PlaceOffers.CountAsync(o => o.OrganisationId == place.Organisation.Id));
            // Nor can it write an offer into the other organisation: the context refuses it (and
            // row-level security would; TenantIsolationTests covers every table in the policy).
            db.PlaceOffers.Add(new PlaceOffer
            {
                Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Centre.Id, InquiryId = ava, RoomId = place.Toddlers.Id,
                StartDate = today.AddDays(30), Days = CareDays.Monday, AnswerBy = today.AddDays(7), OfferedAtUtc = DateTimeOffset.UtcNow,
                OfferedByName = "Other director", AnswerLinkHash = WaitlistLinks.Create().Hash,
            });
            await Assert.ThrowsAsync<TenantViolationException>(() => db.SaveChangesAsync());
        }
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id)))
        {
            var kept = await db.PlaceOffers.SingleAsync(o => o.InquiryId == ava);
            Assert.Null(kept.WithdrawnAtUtc);
        }
    }
}
