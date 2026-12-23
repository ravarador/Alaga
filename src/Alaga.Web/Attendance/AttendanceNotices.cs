using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Attendance;

/// <summary>Something a family told the centre, as a guardian's page shows it.</summary>
/// <param name="MayTakeBack">Whether it is this guardian's own word, and still to come or under way.</param>
/// <param name="HasBegun">An absence that began before today: it ends early, and the days before stay.</param>
public sealed record FamilyNotice(AttendanceNoticeRecord Notice, bool MayTakeBack, bool HasBegun);

/// <summary>What a guardian's page shows to tell the centre about their child's days.</summary>
/// <param name="ChildName">The name the child goes by.</param>
/// <param name="MayNameSomeone">Whether this guardian may have someone else pick the child up: only one who may pick them up themselves.</param>
/// <param name="NextDay">The day they most likely mean: today while the child is still to come or here, otherwise the next one they come.</param>
/// <param name="Told">What stands from today on, in the order of the days.</param>
public sealed record FamilyNotices(
    Guid ChildId, string ChildName, string CentreName, DateOnly Today, TimeZoneInfo TimeZone, bool MayNameSomeone, DateOnly NextDay, IReadOnlyList<FamilyNotice> Told)
{
    /// <summary>What this guardian told last, for a word of thanks that says what the centre now knows.</summary>
    public AttendanceNoticeRecord? LastTold => Told.Where(t => t.MayTakeBack).MaxBy(t => t.Notice.RecordedAtUtc)?.Notice;
}

/// <summary>What a child's page in the office shows about their family's word.</summary>
/// <param name="People">Who in the family staff may have spoken with: the child's contacts, guardians first, without anyone who may not pick them up.</param>
/// <param name="Standing">What stands from today on, in the order of the days.</param>
/// <param name="History">Everything ever said, the last first.</param>
public sealed record ChildNotices(
    Guid ChildId, string ChildName, Guid CentreId, bool CanManage, DateOnly Today, TimeOnly Now, TimeZoneInfo TimeZone, IReadOnlyList<string> People,
    IReadOnlyList<AttendanceNoticeRecord> Standing, IReadOnlyList<AttendanceNoticeRecord> History);

/// <summary>
/// What families say about their child's coming or going, and the times nobody answered (gaps in the
/// plan, task 2). A guardian tells the centre on their own page; staff write down what they heard, or that
/// they tried, on the classroom tablet or on the child's page in the office. Every tablet and open office
/// page of the centre hears of it at once. A word is only ever taken back: a guardian their own, the
/// centre's managers any. The rules are <see cref="AttendanceNoticeRules"/>'s, everywhere.
/// </summary>
/// <remarks>
/// Someone who isn't on the pickup list may pick a child up on the one day a parent named them for. Only a
/// guardian who may pick the child up can name them, or a manager who heard it from one, and never someone
/// marked as not allowed to. The parent gets an email about it, in case it wasn't them.
/// </remarks>
public sealed class AttendanceNoticeService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, FamilyService? family = null, IEmailSender? email = null,
    IConfiguration? configuration = null, ILogger<AttendanceNoticeService>? logger = null, ClassroomChanges? changes = null, TabletPushQueue? push = null,
    FamilyPushQueue? toFamilies = null)
{
    /// <summary>How many days back the office may still write down an absence, or a call nobody answered.</summary>
    public const int DaysBack = 31;

    public const string NotFound = "That child wasn't found.";

    public const string CantTell = "There's no child here that you can see.";

    public const string CantRecord = "You can't write this down at this centre.";

    public const string OnlyManagersName = "Only the centre's director or owner can let someone who isn't on the pickup list pick a child up. They do it on the child's page.";

    public const string OnlyManagersTakeBack = "Only the centre's director or owner can take this back.";

    public const string CallTheCentre = "This can't be done here. Please call the centre.";

    public const string IdUsed = "Something else was already stored with this id.";

    /// <summary>The page where a guardian tells the centre about a child's days.</summary>
    public static string FamilyPath(Guid childId) => $"/app/family/{childId}/tell";

    /// <summary>What a guardian's page shows; null when the child isn't theirs to see.</summary>
    public async Task<FamilyNotices?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        var me = AlagaClaims.UserIdOf(currentUser.User);
        var centre = link.Child.Centre;
        var (zone, today, now) = Now(centre.TimeZoneId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.AttendanceNotices.AsNoTracking()
            .Where(n => n.CentreId == link.Child.CentreId && n.ChildId == childId && n.LastDay >= today && n.Kind != AttendanceNoticeKind.NoAnswer)
            .ToListAsync(cancellationToken);
        var mine = rows.Where(r => me is not null && r.RecordedByUserId == me && r.Heard == HeardBy.FamilyPage).Select(r => r.Id).ToHashSet();
        var presence = await PresenceAsync(db, link.Child.CentreId, childId, today, zone, cancellationToken);
        var calendar = await CalendarService.OfAsync(db, centre.Id, today, today.AddDays(CalendarRules.MaxDays + 7), cancellationToken);
        var closesAt = calendar.ClosesEarlyAt(today, link.Child.RoomId) ?? (centre.IsOpen24Hours ? null : centre.ClosesAt);
        var isOver = presence is { Status: ChildStatus.CheckedOut, LeftFor: not LeavingFor.School } || now >= closesAt;
        var weeks = await ChildScheduleService.AllAsync(db, [childId], cancellationToken);
        return new FamilyNotices(
            childId, GoesBy(link.Child), centre.Name, today, zone, link.Pickup == PickupPermission.MayPickUp,
            // Whoever writes in the evening mostly means tomorrow, and on a Friday evening the Monday.
            UsualWeekRules.NextDay(weeks.GetValueOrDefault(childId) ?? [], isOver ? today.AddDays(1) : today, calendar, link.Child.RoomId),
            [.. AttendanceNoticeRules.StandingFrom([.. rows.Select(r => r.ToRecord())], today)
                .Select(n => new FamilyNotice(n, mine.Contains(n.Id), n.Kind == AttendanceNoticeKind.Away && n.FirstDay < today))]);
    }

    /// <summary>A guardian tells the centre about their child's day. Null when it is told; otherwise why not.</summary>
    /// <param name="said">What they said; who they are is taken from the account.</param>
    public async Task<string?> TellAsync(Guid childId, AttendanceNoticeRecord said, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(said);
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return Words.Of(CantTell);
        }
        var child = link.Child;
        var name = Shorten(link.Contact.FullName);
        var notice = AttendanceNoticeRules.Tidy(said with { ChildId = childId, ToldBy = name, Heard = HeardBy.FamilyPage });
        if (notice.Kind == AttendanceNoticeKind.NoAnswer || (notice.Person is not null && link.Pickup != PickupPermission.MayPickUp))
        {
            return Words.Of(CallTheCentre);
        }
        var (zone, today, now) = Now(child.Centre.TimeZoneId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CheckAsync(db, notice, today, now, today, child, cancellationToken) is { } problem)
        {
            return problem;
        }
        switch (await StoredAsync(db, child.CentreId, notice, cancellationToken))
        {
            case { IsSame: true }:
                return null;
            case not null:
                // Sent from a page the browser had kept, with other words typed in: something new.
                notice = notice with { Id = Guid.NewGuid() };
                break;
        }
        // Said without a reason: this guardian may not know that someone is kept from the child.
        if (notice.Person is { } person && await RestrictedAsync(db, childId, person, cancellationToken) is not null)
        {
            return Words.Of(CallTheCentre);
        }
        if (WhereItCannotBe(notice, GoesBy(child), await PresenceAsync(db, child.CentreId, childId, today, zone, cancellationToken), today) is { } where)
        {
            return where;
        }
        if (await StoreAsync(db, link.OrganisationId, child.CentreId, notice, name, cancellationToken) is { } meanwhile)
        {
            return meanwhile.IsSame ? null : Words.Of(IdUsed);
        }
        Announce(link.OrganisationId, child.CentreId, notice, today);
        if (notice.Person is not null)
        {
            await ConfirmAsync(link, notice, cancellationToken);
        }
        return null;
    }

    /// <summary>
    /// A guardian takes back what they said themselves. Of an absence that began before today, the days
    /// before stay: the child is back today. Null when it is done; otherwise why not.
    /// </summary>
    public async Task<string?> TakeBackAsFamilyAsync(Guid childId, Guid noticeId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link || AlagaClaims.UserIdOf(currentUser.User) is not { } me)
        {
            return Words.Of(CantTell);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var notice = await db.AttendanceNotices.SingleOrDefaultAsync(
            n => n.Id == noticeId && n.ChildId == childId && n.CentreId == link.Child.CentreId && n.RecordedByUserId == me && n.Heard == HeardBy.FamilyPage, cancellationToken);
        var (_, today, _) = Now(link.Child.Centre.TimeZoneId);
        if (notice is null || notice.LastDay < today)
        {
            return Words.Of(CallTheCentre);
        }
        await TakeBackAsync(db, notice, Shorten(link.Contact.FullName), today, cancellationToken);
        return null;
    }

    /// <summary>What a child's page in the office shows, or null when the child isn't the person's to see.</summary>
    public async Task<ChildNotices?> ForCentreAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleOrDefaultAsync(c => c.Id == childId, cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return null;
        }
        var (zone, today, now) = Now(child.Centre.TimeZoneId);
        var notices = (await db.AttendanceNotices.AsNoTracking()
                .Where(n => n.CentreId == child.CentreId && n.ChildId == childId)
                .OrderByDescending(n => n.RecordedAtUtc).ThenByDescending(n => n.Id)
                .ToListAsync(cancellationToken))
            .Select(n => n.ToRecord())
            .ToList();
        var people = await db.ChildContacts.AsNoTracking()
            .Where(l => l.ChildId == childId && l.Pickup != PickupPermission.MayNotPickUp)
            .OrderByDescending(l => l.IsGuardian).ThenBy(l => l.Contact.FullName)
            .Select(l => l.Contact.FullName)
            .ToListAsync(cancellationToken);
        return new ChildNotices(
            childId, GoesBy(child), child.CentreId, ChildrenAccess.CanManage(currentUser.User, child.CentreId), today, now, zone, people,
            AttendanceNoticeRules.StandingFrom(notices, today), notices);
    }

    /// <summary>
    /// Staff write down what a family said, or that nobody answered: on a tablet of the centre, or signed
    /// in. Null when it is stored, now or before; otherwise why not.
    /// </summary>
    public async Task<string?> RecordAsync(Guid centreId, AttendanceNoticeRecord input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var user = currentUser.User;
        var manages = ChildrenAccess.CanManage(user, centreId);
        if (!ChildrenAccess.CanSee(user, centreId) && TabletClaims.CentreIdOf(user) != centreId)
        {
            return Words.Of(CantRecord);
        }
        var notice = AttendanceNoticeRules.Tidy(input);
        if (notice.Heard == HeardBy.FamilyPage)
        {
            return Words.Of(CantRecord);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await StoredAsync(db, centreId, notice, cancellationToken) is { } before)
        {
            return before.IsSame ? null : Words.Of(IdUsed);
        }
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleOrDefaultAsync(c => c.Id == notice.ChildId && c.CentreId == centreId, cancellationToken);
        if (child is null)
        {
            return Words.Of(NotFound);
        }
        var (zone, today, now) = Now(child.Centre.TimeZoneId);
        if (await CheckAsync(db, notice, today, now, manages ? today.AddDays(-DaysBack) : today, child, cancellationToken) is { } problem)
        {
            return problem;
        }
        if (notice.Person is { } person)
        {
            // As for the pickup list itself, which only they change.
            if (!manages)
            {
                return Words.Of(OnlyManagersName);
            }
            if (await RestrictedAsync(db, child.Id, person, cancellationToken) is { } restricted)
            {
                return Words.Of("{0} may not pick up {1}.", restricted, GoesBy(child));
            }
        }
        if (WhereItCannotBe(notice, GoesBy(child), await PresenceAsync(db, centreId, child.Id, today, zone, cancellationToken), today) is { } where)
        {
            return where;
        }
        if (await StoreAsync(db, child.OrganisationId, centreId, notice, await NameOfAsync(db, cancellationToken), cancellationToken) is { } meanwhile)
        {
            return meanwhile.IsSame ? null : Words.Of(IdUsed);
        }
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>
    /// A manager takes back something said about a child. Null when it is done; otherwise why not.
    /// </summary>
    /// <param name="isBack">For an absence that began before today: true when the child is back today, so the days before stay; false when it was a mistake, so none of it stands.</param>
    public async Task<string?> TakeBackAsync(Guid childId, Guid noticeId, bool isBack = false, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var notice = await db.AttendanceNotices.SingleOrDefaultAsync(n => n.Id == noticeId && n.ChildId == childId, cancellationToken);
        if (notice is null || !ChildrenAccess.CanSee(currentUser.User, notice.CentreId))
        {
            return Words.Of(NotFound);
        }
        if (!ChildrenAccess.CanManage(currentUser.User, notice.CentreId))
        {
            return Words.Of(OnlyManagersTakeBack);
        }
        var zone = await db.Centres.AsNoTracking().Where(c => c.Id == notice.CentreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken);
        await TakeBackAsync(db, notice, await NameOfAsync(db, cancellationToken), isBack ? Now(zone).Today : notice.FirstDay, cancellationToken);
        return null;
    }

    /// <summary>Everything that stands at a centre about any day of a stretch, by child: about every child, or one.</summary>
    internal static async Task<ILookup<Guid, AttendanceNoticeRecord>> StandingAsync(
        AlagaDbContext db, Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken, Guid? childId = null) =>
        (await db.AttendanceNotices.AsNoTracking()
            .Where(n => n.CentreId == centreId && n.FirstDay <= to && n.LastDay >= from && (n.TakenBackAtUtc == null || n.TakenBackFrom > from))
            .Where(n => childId == null || n.ChildId == childId)
            .ToListAsync(cancellationToken))
        .Select(n => n.ToRecord())
        .ToLookup(n => n.ChildId);

    /// <summary>
    /// Why a child couldn't be released to someone who isn't on the pickup list, by the id a tablet sent, or
    /// null when a parent named them for that day. Their word may be the one that stood when the child left
    /// or the one that stands now: a tablet that was offline sends a check-out late.
    /// </summary>
    internal static async Task<string?> CheckReleaseAsync(
        AlagaDbContext db, Guid centreId, Guid childId, Guid noticeId, DateTimeOffset leftAtUtc, CancellationToken cancellationToken)
    {
        var rows = await db.AttendanceNotices.AsNoTracking()
            .Where(n => n.CentreId == centreId && n.ChildId == childId && n.Kind == AttendanceNoticeKind.Pickup)
            .ToListAsync(cancellationToken);
        var said = rows.Select(n => n.ToRecord()).ToList();
        if (said.SingleOrDefault(n => n.Id == noticeId) is not { Person: { } person } named)
        {
            return Words.Of("That person isn't on this child's pickup list.");
        }
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleAsync(c => c.Id == childId, cancellationToken);
        var day = CentreTime.DayAt(leftAtUtc, child.Centre.TimeZoneId);
        if (!named.IsAbout(day))
        {
            return Words.Of("{0} could pick {1} up only on {2}.", person.Name, GoesBy(child), Dates.Format(named.FirstDay, "MMMM d"));
        }
        if (await RestrictedAsync(db, childId, person, cancellationToken) is { } restricted)
        {
            return Words.Of("{0} may not pick up {1}.", restricted, GoesBy(child));
        }
        return DayNotices.On(said, day, leftAtUtc).Pickups.Concat(DayNotices.On(said, day).Pickups).Any(n => n.Id == noticeId)
            ? null
            : Words.Of("{0} may no longer pick {1} up: the family changed it.", person.Name, GoesBy(child));
    }

    /// <summary>The name of someone marked as not allowed to pick the child up who is the person a parent named, or null.</summary>
    internal static async Task<string?> RestrictedAsync(AlagaDbContext db, Guid childId, NamedPerson person, CancellationToken cancellationToken) =>
        Restricted(
            (await db.ChildContacts.AsNoTracking()
                .Where(l => l.ChildId == childId && l.Pickup == PickupPermission.MayNotPickUp)
                .Select(l => new { l.Contact.FullName, l.Contact.Phone })
                .ToListAsync(cancellationToken))
            .Select(c => (c.FullName, c.Phone)), person);

    /// <summary>The same, among people already read.</summary>
    public static string? Restricted(IEnumerable<(string Name, string? Phone)> mayNotPickUp, NamedPerson person) =>
        mayNotPickUp.Where(c => AttendanceNoticeRules.IsSamePerson(person, c.Name, c.Phone)).Select(c => c.Name).FirstOrDefault();

    /// <summary>
    /// What is wrong with a word about a child's day, or null: the rules, with the hours the centre has that
    /// day, and that nobody comes late or is picked up on a day their room is closed.
    /// </summary>
    private static async Task<string?> CheckAsync(
        AlagaDbContext db, AttendanceNoticeRecord notice, DateOnly today, TimeOnly now, DateOnly earliest, Child child, CancellationToken cancellationToken)
    {
        var centre = child.Centre;
        var calendar = await CalendarService.OfAsync(db, centre.Id, notice.FirstDay, notice.FirstDay, cancellationToken);
        var closesAt = centre.IsOpen24Hours ? null : calendar.ClosesEarlyAt(notice.FirstDay, child.RoomId) ?? centre.ClosesAt;
        return AttendanceNoticeRules.Check(notice, today, now, earliest, centre.IsOpen24Hours ? null : centre.OpensAt, closesAt)
            ?? (notice.Kind is AttendanceNoticeKind.Late or AttendanceNoticeKind.Pickup && calendar.Closing(notice.FirstDay, child.RoomId) is { } closing
                ? Words.Of("The centre is closed that day: {0}.", CalendarWords.Title(closing))
                : null);
    }

    /// <summary>Why a word about today can't be right with where the child is, or null.</summary>
    private static string? WhereItCannotBe(AttendanceNoticeRecord notice, string child, ChildPresence? presence, DateOnly today) => (notice.Kind, presence) switch
    {
        _ when !notice.IsAbout(today) => null,
        (AttendanceNoticeKind.Away, { Status: ChildStatus.Present }) => Words.Of("{0} is at the centre now. For the days after today, choose a later first day.", child),
        (AttendanceNoticeKind.Late, { Status: ChildStatus.Present }) => Words.Of("{0} is at the centre now.", child),
        // Gone to school, a child can still come back and be picked up later.
        (AttendanceNoticeKind.Pickup, { Status: ChildStatus.CheckedOut, LeftFor: not LeavingFor.School }) => Words.Of("{0} has already left the centre today.", child),
        _ => null,
    };

    private static async Task<ChildPresence?> PresenceAsync(
        AlagaDbContext db, Guid centreId, Guid childId, DateOnly today, TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var (from, until) = AttendanceService.DayInUtc(today, zone);
        var events = await AttendanceService.EventsOfAsync(db, centreId, childId, from, until, cancellationToken);
        return AttendanceReplay.Replay(events).Children.GetValueOrDefault(childId);
    }

    /// <summary>A notice already stored with an id, and whether it says the same as the one sent now.</summary>
    private sealed record Before(bool IsSame);

    private static async Task<Before?> StoredAsync(AlagaDbContext db, Guid centreId, AttendanceNoticeRecord notice, CancellationToken cancellationToken) =>
        await db.AttendanceNotices.AsNoTracking().SingleOrDefaultAsync(n => n.Id == notice.Id, cancellationToken) is { } stored
            ? new Before(IsSame(stored, centreId, notice))
            : null;

    /// <summary>Stores a checked notice. Null when it is stored now; otherwise what was stored with its id before.</summary>
    private async Task<Before?> StoreAsync(
        AlagaDbContext db, Guid organisationId, Guid centreId, AttendanceNoticeRecord notice, string recordedBy, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        db.AttendanceNotices.Add(new AttendanceNotice
        {
            Id = notice.Id,
            OrganisationId = organisationId,
            CentreId = centreId,
            ChildId = notice.ChildId,
            Kind = notice.Kind,
            FirstDay = notice.FirstDay,
            LastDay = notice.LastDay,
            At = notice.At,
            Reason = notice.Reason,
            PersonName = notice.Person?.Name,
            PersonRelationship = notice.Person?.Relationship,
            PersonPhone = notice.Person?.Phone,
            Note = notice.Note,
            ToldBy = notice.ToldBy,
            Heard = notice.Heard,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = recordedBy,
            RecordedByUserId = AlagaClaims.UserIdOf(user),
            TabletId = TabletClaims.TabletIdOf(user),
            RecordedByStaffMemberId = TabletClaims.StaffMemberIdOf(user),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: SQL Server's duplicate-key error. The same notice arrived twice at once and the other
            // send stored it first; or the id belongs to one this organisation can't see.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            return await StoredAsync(again, centreId, notice, cancellationToken) ?? new Before(IsSame: false);
        }
    }

    /// <param name="from">The first day it no longer stands; its own first day when that is later.</param>
    private async Task TakeBackAsync(AlagaDbContext db, AttendanceNotice notice, string by, DateOnly from, CancellationToken cancellationToken)
    {
        if (notice.TakenBackAtUtc is not null)
        {
            // A second tap, or someone else, did it already.
            return;
        }
        notice.TakenBackAtUtc = time.GetUtcNow();
        notice.TakenBackByName = by;
        notice.TakenBackFrom = from <= notice.FirstDay || from > notice.LastDay ? notice.FirstDay : from;
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(notice.CentreId);
    }

    /// <summary>Open screens hear of it at once; app tablets that are closed or locked, when it is about today.</summary>
    private void Announce(Guid organisationId, Guid centreId, AttendanceNoticeRecord notice, DateOnly today)
    {
        changes?.Publish(centreId);
        if (notice.IsAbout(today))
        {
            push?.Enqueue(new CentrePush(organisationId, centreId, TabletPushing.FamilyNotice));
        }
    }

    /// <summary>
    /// Tells the guardian by email and on their phone that someone else picks their child up, whatever
    /// their settings: if another person used their account, they learn of it. An email that doesn't go
    /// out doesn't undo it.
    /// </summary>
    private async Task ConfirmAsync(ChildContact link, AttendanceNoticeRecord notice, CancellationToken cancellationToken)
    {
        toFamilies?.Enqueue(FamilyPush.For(link.OrganisationId, FamilyNews.Pickup, link.ContactId, () => new FamilyNote(
            link.Child.Centre.Name, Words.Of("{0}. If you didn't do this, call the centre now.", Subject(notice, GoesBy(link.Child))),
            FamilyPath(notice.ChildId), $"pickup-{notice.Id:N}")));
        if (email is null || string.IsNullOrWhiteSpace(link.Contact.Email))
        {
            return;
        }
        var linkBase = configuration?[ScheduledReportSender.PublicBaseUrlSetting];
        var page = string.IsNullOrWhiteSpace(linkBase) ? null : linkBase.TrimEnd('/') + FamilyPath(notice.ChildId);
        try
        {
            await email.SendAsync(Email(link.Contact.Email.Trim(), GoesBy(link.Child), link.Child.Centre.Name, notice, page), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger?.LogWarning(e, "The email about who picks up child {ChildId} didn't go out", notice.ChildId);
        }
    }

    /// <summary>The email to a guardian who named someone, in the language they are using now.</summary>
    public static EmailMessage Email(string to, string childName, string centreName, AttendanceNoticeRecord notice, string? link)
    {
        ArgumentNullException.ThrowIfNull(notice);
        var person = notice.Person ?? throw new ArgumentException("This word names nobody.", nameof(notice));
        var day = Dates.Format(notice.FirstDay, "dddd, MMMM d");
        return new EmailMessage(to, Subject(notice, childName), string.Join("\n",
            Words.Of("You told {0} that {1} ({2}) picks up {3} on {4}.", centreName, person.Name, person.Relationship, childName, day),
            "",
            Words.Of("Ask them to bring photo ID: the staff check it. They can pick up {0} on that day only.", childName),
            "",
            Words.Of("If you didn't do this, call the centre now, and change your password."),
            "",
            link is null ? Words.Of("To take it back, open Alaga and choose {0} under My children.", childName) : Words.Of("To take it back, open Alaga:")), link);
    }

    private static string Subject(AttendanceNoticeRecord notice, string childName) =>
        Words.Of("{0} picks up {1} on {2}", notice.Person?.Name, childName, Dates.Format(notice.FirstDay, "dddd, MMMM d"));

    /// <summary>Who is writing it down: the staff member who unlocked the tablet, or the signed-in person.</summary>
    private async Task<string> NameOfAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        var name = TabletClaims.StaffMemberIdOf(user) is { } staffId
            ? await db.Staff.AsNoTracking().Where(s => s.Id == staffId).Select(s => s.FullName).SingleOrDefaultAsync(cancellationToken)
            : AlagaClaims.DisplayNameOf(user);
        return Shorten(string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim());
    }

    private static string Shorten(string name) => name.Length <= AttendanceNoticeRules.MaxNameLength ? name : name[..AttendanceNoticeRules.MaxNameLength];

    internal static string GoesBy(Child child) => string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName.Trim();

    private (TimeZoneInfo Zone, DateOnly Today, TimeOnly Time) Now(string timeZoneId)
    {
        var zone = CentreTime.Zone(timeZoneId);
        var local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime;
        return (zone, DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local));
    }

    /// <summary>Whether a stored notice says the same as one sent now, whoever sends it and whenever.</summary>
    private static bool IsSame(AttendanceNotice stored, Guid centreId, AttendanceNoticeRecord notice) =>
        stored.CentreId == centreId && Said(stored.ToRecord()) == Said(notice);

    private static AttendanceNoticeRecord Said(AttendanceNoticeRecord notice) =>
        notice with { RecordedAtUtc = default, RecordedBy = null, TakenBackAtUtc = null, TakenBackBy = null, TakenBackFrom = null };
}
