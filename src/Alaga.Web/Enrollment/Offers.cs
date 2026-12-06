using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Ratios.Localization;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Enrollment;

/// <summary>Where an offer stands. Only <see cref="Open"/> can be answered or withdrawn.</summary>
public enum OfferState
{
    Open,
    Accepted,
    Declined,
    DeclinedAndLeft,
    Lapsed,
    Withdrawn,
}

/// <summary>What the director fills in to offer a place.</summary>
public sealed record OfferInput(Guid InquiryId, Guid? RoomId, DateOnly? StartDate, CareDays Days, DateOnly? AnswerBy);

/// <summary>A room a place can be offered in, with how many places are taken or promised.</summary>
public sealed record OfferRoom(Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity, int Taken);

/// <summary>An offer as the centre sees it.</summary>
public sealed record OfferRow(
    Guid Id, Guid InquiryId, string RoomName, DateOnly StartDate, CareDays Days, DateOnly AnswerBy, OfferState State,
    DateTimeOffset OfferedAt, string OfferedBy, DateTimeOffset? AnsweredAt);

/// <summary>An offer as the family's link shows it.</summary>
public sealed record FamilyOffer(
    string CentreName, string ChildFirstName, string RoomName, DateOnly StartDate, CareDays Days, DateOnly AnswerBy, OfferState State);

/// <summary>
/// The rules for offers (Milestone 2.5, task 3). The answer-by date and its default of a week are
/// Alaga's, not Ontario's: O. Reg. 137/15 sets no time for a family to answer, and s. 75.1 leaves
/// the order of offers to the centre's written policy.
/// </summary>
public static class OfferRules
{
    /// <summary>Days a family has to answer, unless the director picks another date.</summary>
    public const int DefaultDaysToAnswer = 7;

    /// <summary>
    /// Where an offer stands on <paramref name="today"/> at the centre. An offer whose child came
    /// off the waitlist some other way counts as withdrawn; one unanswered after its answer-by day
    /// has lapsed.
    /// </summary>
    public static OfferState StateOf(PlaceOffer offer, bool childOffWaitlist, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return offer.Answer switch
        {
            OfferAnswer.Accepted => OfferState.Accepted,
            OfferAnswer.Declined => OfferState.Declined,
            OfferAnswer.DeclinedAndLeft => OfferState.DeclinedAndLeft,
            _ when offer.WithdrawnAtUtc is not null || childOffWaitlist => OfferState.Withdrawn,
            _ when today > offer.AnswerBy => OfferState.Lapsed,
            _ => OfferState.Open,
        };
    }

    /// <summary>The answer-by date a new offer starts with: a week from today, or the start date if sooner.</summary>
    public static DateOnly DefaultAnswerBy(DateOnly today, DateOnly start)
    {
        var week = today.AddDays(DefaultDaysToAnswer);
        return week < start ? week : start;
    }

    /// <summary>What is wrong with an offer, or nothing.</summary>
    public static IReadOnlyList<string> Check(OfferInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.RoomId is null)
        {
            problems.Add(Words.Of("Choose the room."));
        }
        if (input.StartDate is not { } start)
        {
            problems.Add(Words.Of("Enter the first day of care."));
        }
        else if (start < today || start > today.AddYears(3))
        {
            problems.Add(Words.Of("The first day should be from today to three years from now."));
        }
        if ((input.Days & CareDays.Weekdays) == CareDays.None || (input.Days & ~CareDays.Weekdays) != CareDays.None)
        {
            problems.Add(Words.Of("Choose at least one day of the week."));
        }
        if (input.AnswerBy is not { } answerBy)
        {
            problems.Add(Words.Of("Enter the last day the family can answer."));
        }
        else if (answerBy < today || (input.StartDate is { } first && answerBy > first))
        {
            problems.Add(Words.Of("The family should answer from today to the first day of care."));
        }
        return problems;
    }

    /// <summary>The state as the centre reads it.</summary>
    public static string Describe(OfferState state) => state switch
    {
        OfferState.Open => Words.Of("Waiting for the family"),
        OfferState.Accepted => Words.Of("Accepted"),
        OfferState.Declined => Words.Of("Declined; still on the waitlist"),
        OfferState.DeclinedAndLeft => Words.Of("Declined, and left the waitlist"),
        OfferState.Lapsed => Words.Of("Lapsed: not answered in time"),
        OfferState.Withdrawn => Words.Of("Withdrawn"),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}

/// <summary>
/// Offers of a place (Milestone 2.5, task 3). A centre's managers
/// (<see cref="SetupAccess.CanManageEnrollment"/>) offer a waiting child a place in a room from a
/// start date; the family gets an email with a private link (only its hash kept) and accepts or
/// declines on their phone, signed out; an offer not answered by its answer-by day lapses. A place
/// accepted takes the child off the waitlist; a family that declines chooses whether to stay on it.
/// A room's places taken count its children and its open and accepted offers, and an offer that
/// would go past the room's licensed capacity is refused.
/// </summary>
public sealed class OfferService(
    IDbContextFactory<AlagaDbContext> dbFactory,
    DbContextOptions<AlagaDbContext> options,
    CurrentUser currentUser,
    TimeProvider time,
    IEmailSender email,
    EnrollmentFormService forms,
    ILogger<OfferService> logger)
{
    /// <summary>The name the audit log shows for a family's answer.</summary>
    public const string ActorName = "Offer link";

    public const string NotAllowed = "You can't offer places at this centre.";

    public const string NotOpen = "This offer can't be answered any more.";

    /// <summary>The rooms at a centre, with places taken or promised.</summary>
    public async Task<IReadOnlyList<OfferRoom>> RoomsAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var today = await TodayAsync(db, centreId, cancellationToken);
        var rooms = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).OrderBy(r => r.Name).ToListAsync(cancellationToken);
        var taken = await TakenAsync(db, centreId, today, cancellationToken);
        return rooms.Select(r => new OfferRoom(r.Id, r.Name, r.AgeGroup, r.LicensedCapacity, taken.GetValueOrDefault(r.Id))).ToList();
    }

    /// <summary>A centre's offers, newest first.</summary>
    public async Task<IReadOnlyList<OfferRow>> OffersAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        Require(centreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zoneId = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        if (zoneId is null)
        {
            return [];
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);
        var offers = await db.PlaceOffers.AsNoTracking()
            .Where(o => o.CentreId == centreId)
            .OrderByDescending(o => o.OfferedAtUtc)
            .Select(o => new { Offer = o, Room = o.Room.Name, Closed = o.Inquiry.ClosedAtUtc != null })
            .ToListAsync(cancellationToken);
        return offers.Select(o => new OfferRow(
            o.Offer.Id, o.Offer.InquiryId, o.Room, o.Offer.StartDate, o.Offer.Days, o.Offer.AnswerBy,
            OfferRules.StateOf(o.Offer, o.Closed, today), TimeZoneInfo.ConvertTime(o.Offer.OfferedAtUtc, zone), o.Offer.OfferedByName,
            o.Offer.AnsweredAtUtc is { } at ? TimeZoneInfo.ConvertTime(at, zone) : null)).ToList();
    }

    /// <summary>Offers a waiting child a place and emails the family the link to answer, on <paramref name="baseUri"/>.</summary>
    public async Task<string?> OfferAsync(OfferInput input, string baseUri, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrEmpty(baseUri);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var inquiry = await db.Inquiries.Include(i => i.Centre).SingleOrDefaultAsync(i => i.Id == input.InquiryId, cancellationToken);
        if (inquiry is null)
        {
            return Words.Of(WaitlistService.NotFound);
        }
        if (!SetupAccess.CanManageEnrollment(currentUser.User, inquiry.CentreId))
        {
            return Words.Of(NotAllowed);
        }
        if (inquiry.ClosedAtUtc is not null)
        {
            return Words.Of("That child is no longer on the waitlist.");
        }
        var today = Today(inquiry.Centre.TimeZoneId);
        if (OfferRules.Check(input, today) is { Count: > 0 } problems)
        {
            return string.Join(" ", problems);
        }
        var earlier = await db.PlaceOffers.AsNoTracking().Where(o => o.InquiryId == inquiry.Id).ToListAsync(cancellationToken);
        if (earlier.Any(o => OfferRules.StateOf(o, childOffWaitlist: false, today) == OfferState.Open))
        {
            return Words.Of("This child already has an offer waiting for an answer. Withdraw it first to offer another.");
        }
        var room = await db.Rooms.SingleOrDefaultAsync(r => r.Id == input.RoomId && r.CentreId == inquiry.CentreId, cancellationToken);
        if (room is null)
        {
            return Words.Of("Choose one of this centre's rooms.");
        }
        var taken = (await TakenAsync(db, inquiry.CentreId, today, cancellationToken)).GetValueOrDefault(room.Id);
        if (taken >= room.LicensedCapacity)
        {
            return Words.Of("{0} is full: its {1} licensed places are taken by its children and the places offered in it.", room.Name, room.LicensedCapacity);
        }

        var (token, hash) = WaitlistLinks.Create();
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = name.Length == 0 ? inquiry.Centre.Name : name;
        name = name.Length > PlaceOffer.MaxNameLength ? name[..PlaceOffer.MaxNameLength] : name;
        var offer = new PlaceOffer
        {
            Id = Guid.NewGuid(), OrganisationId = inquiry.OrganisationId, CentreId = inquiry.CentreId, InquiryId = inquiry.Id,
            RoomId = room.Id, StartDate = input.StartDate!.Value, Days = input.Days, AnswerBy = input.AnswerBy!.Value,
            OfferedAtUtc = time.GetUtcNow(), OfferedByName = name, AnswerLinkHash = hash,
        };
        db.PlaceOffers.Add(offer);
        await db.SaveChangesAsync(cancellationToken);

        var link = $"{baseUri.TrimEnd('/')}{Path(token)}";
        try
        {
            // Milestone 4.4: in the language the family used on their inquiry.
            await email.SendAsync(Alaga.Web.Localization.Languages.In(inquiry.Language, () => new EmailMessage(
                inquiry.ParentEmail,
                Words.Of("A place for {0} at {1}", inquiry.ChildFirstName, inquiry.Centre.Name),
                Words.Of("{0} is offering {1} a place in {2} from {3}, {4}.", inquiry.Centre.Name, inquiry.ChildFirstName, room.Name,
                    Dates.Format(offer.StartDate, "MMMM d, yyyy"), InquiryService.Describe(offer.Days)) + "\n\n"
                + Words.Of("Please accept or decline by the end of {0}: {1}", Dates.Format(offer.AnswerBy, "MMMM d, yyyy"), link) + "\n"
                + Words.Of("If you don't answer by then, the offer lapses."), link)), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Without the email the family has no link, so the offer can't be answered: withdraw it.
            logger.LogWarning(e, "The email for offer {OfferId} didn't go out; the offer is withdrawn", offer.Id);
            offer.WithdrawnAtUtc = time.GetUtcNow();
            offer.WithdrawnByName = name;
            await db.SaveChangesAsync(CancellationToken.None);
            return Words.Of("The email to the family didn't go out, so the offer was withdrawn. Try again later.");
        }
        return null;
    }

    /// <summary>Withdraws an offer the family hasn't answered.</summary>
    public async Task<string?> WithdrawAsync(Guid offerId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var offer = await db.PlaceOffers.Include(o => o.Inquiry).ThenInclude(i => i.Centre)
            .SingleOrDefaultAsync(o => o.Id == offerId, cancellationToken);
        if (offer is null)
        {
            return Words.Of("That offer isn't there any more. Reload the page.");
        }
        if (!SetupAccess.CanManageEnrollment(currentUser.User, offer.CentreId))
        {
            return Words.Of(NotAllowed);
        }
        if (OfferRules.StateOf(offer, offer.Inquiry.ClosedAtUtc is not null, Today(offer.Inquiry.Centre.TimeZoneId)) != OfferState.Open)
        {
            return Words.Of("Only an offer waiting for an answer can be withdrawn.");
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        offer.WithdrawnAtUtc = time.GetUtcNow();
        offer.WithdrawnByName = name.Length == 0 ? offer.Inquiry.Centre.Name : name.Length > PlaceOffer.MaxNameLength ? name[..PlaceOffer.MaxNameLength] : name;
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>The offer behind a family's link, or null when the link isn't one of ours. Signed out.</summary>
    public async Task<FamilyOffer?> FamilyOfferAsync(string? token, CancellationToken cancellationToken = default)
    {
        await using var db = SystemContext();
        if (await FindAsync(db, token, cancellationToken) is not { } offer)
        {
            return null;
        }
        return new FamilyOffer(
            offer.Centre.Name, offer.Inquiry.ChildFirstName, offer.Room.Name, offer.StartDate, offer.Days, offer.AnswerBy,
            OfferRules.StateOf(offer, offer.Inquiry.ClosedAtUtc is not null, Today(offer.Centre.TimeZoneId)));
    }

    /// <summary>
    /// The family's answer, from their link, signed out. Accepting takes the child off the waitlist
    /// and starts the enrollment forms (task 4), with an email on <paramref name="baseUri"/> to set up
    /// the family's account; declining keeps the child on the waitlist unless the family says to
    /// take them off.
    /// </summary>
    public async Task<string?> AnswerAsync(string? token, OfferAnswer answer, string baseUri, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(baseUri);
        if (!Enum.IsDefined(answer))
        {
            return Words.Of("Choose to accept or decline.");
        }
        Guid organisationId;
        Guid offerId;
        await using (var system = SystemContext())
        {
            if (await FindAsync(system, token, cancellationToken) is not { } found)
            {
                return Words.Of("This offer's link isn't right. Use the link in the centre's email.");
            }
            (organisationId, offerId) = (found.OrganisationId, found.Id);
        }

        await using var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.ForOrganisation(organisationId)), new FixedAuditActor(null, ActorName), time);
        var offer = await db.PlaceOffers.Include(o => o.Inquiry).Include(o => o.Room).Include(o => o.Centre)
            .SingleAsync(o => o.Id == offerId, cancellationToken);
        if (OfferRules.StateOf(offer, offer.Inquiry.ClosedAtUtc is not null, Today(offer.Centre.TimeZoneId)) != OfferState.Open)
        {
            return Words.Of(NotOpen);
        }
        var now = time.GetUtcNow();
        offer.Answer = answer;
        offer.AnsweredAtUtc = now;
        var reason = answer switch
        {
            OfferAnswer.Accepted => $"Accepted a place in {offer.Room.Name} from {offer.StartDate.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.GetCultureInfo("en-CA"))}",
            OfferAnswer.DeclinedAndLeft => "Declined a place and asked to come off the waitlist",
            _ => null,
        };
        if (reason is not null)
        {
            offer.Inquiry.ClosedAtUtc = now;
            offer.Inquiry.ClosedReason = reason.Length > Inquiry.MaxReasonLength ? reason[..Inquiry.MaxReasonLength] : reason;
            offer.Inquiry.ClosedByName = offer.Inquiry.ParentName;
        }
        await db.SaveChangesAsync(cancellationToken);
        if (answer == OfferAnswer.Accepted)
        {
            await forms.StartAsync(offer.Id, baseUri, ActorName, cancellationToken);
        }
        return null;
    }

    /// <summary>The family's link to answer an offer.</summary>
    public static string Path(string token) => $"/offer/{token}";

    /// <summary>
    /// Places taken or promised in each of a centre's rooms: its children, and its offers that are
    /// open or accepted. Task 5 links an accepted offer to the child it becomes, so it isn't counted twice.
    /// </summary>
    private static async Task<Dictionary<Guid, int>> TakenAsync(AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken)
    {
        var children = await db.Children.Where(c => c.CentreId == centreId && c.RoomId != null)
            .GroupBy(c => c.RoomId!.Value)
            .Select(g => new { Room = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Room, g => g.Count, cancellationToken);
        var offers = await db.PlaceOffers.AsNoTracking().Where(o => o.CentreId == centreId)
            .Select(o => new { Offer = o, Closed = o.Inquiry.ClosedAtUtc != null })
            .ToListAsync(cancellationToken);
        foreach (var o in offers)
        {
            // An accepted place whose child has started counts once, as the child in the room.
            if (OfferRules.StateOf(o.Offer, o.Closed, today) is OfferState.Open or OfferState.Accepted && o.Offer.ChildId is null)
            {
                children[o.Offer.RoomId] = children.GetValueOrDefault(o.Offer.RoomId) + 1;
            }
        }
        return children;
    }

    private static Task<PlaceOffer?> FindAsync(AlagaDbContext db, string? token, CancellationToken cancellationToken) =>
        WaitlistLinks.HashOf(token) is { } hash
            ? db.PlaceOffers.AsNoTracking().Include(o => o.Centre).Include(o => o.Inquiry).Include(o => o.Room)
                .SingleOrDefaultAsync(o => o.AnswerLinkHash == hash, cancellationToken)
            : Task.FromResult<PlaceOffer?>(null);

    private async Task<DateOnly> TodayAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var zone = await db.Centres.Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleOrDefaultAsync(cancellationToken);
        return zone is null ? DateOnly.MinValue : Today(zone);
    }

    private void Require(Guid centreId)
    {
        if (!SetupAccess.CanManageEnrollment(currentUser.User, centreId))
        {
            throw new InvalidOperationException(NotAllowed);
        }
    }

    private DateOnly Today(string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);

    private AlagaDbContext SystemContext() =>
        new(options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System, time);
}
