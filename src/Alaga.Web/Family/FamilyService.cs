using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Children;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

namespace Alaga.Web.Family;

/// <summary>One of a parent's children, as the parent's own pages show them.</summary>
public sealed record FamilyChild(
    Guid Id, string DisplayName, string FirstName, string LastName, string AgeText, DateOnly DateOfBirth, DateOnly? StartDate,
    string CentreName, string? RoomName, string Relationship, string? PhotoUrl,
    IReadOnlyList<HealthBadge> Badges, IReadOnlyList<AlertRow> Alerts, string Province);

/// <summary>One day's daily report as a child's guardians see it once it was sent (Milestone 1.3, task 4).</summary>
public sealed record FamilyReport(
    Guid ChildId, string ChildName, string CentreName, DateOnly Date, TimeZoneInfo TimeZone, IReadOnlyList<Alaga.Ratios.ReportEntryRecord> Entries,
    IReadOnlyList<FamilyPhoto> Photos);

/// <summary>
/// A room photo a family may see (Milestone 1.4, task 3): when it was taken, in the centre's
/// time, its caption, and a link made for the signed-in parent that works for 15 minutes. The
/// other children in it aren't named. Its likes and comments are this child's family's only
/// (task 4): who liked it, whether the signed-in parent did, and the comments in order.
/// </summary>
public sealed record FamilyPhoto(
    Guid Id, DateTimeOffset TakenAt, string? Caption, string? Url,
    bool LikedByMe = false, IReadOnlyList<string>? LikedBy = null, IReadOnlyList<FamilyPhotoComment>? Comments = null);

/// <summary>A comment on a photo, by a guardian of the same child, at a time in the centre's time zone.</summary>
public sealed record FamilyPhotoComment(string Name, string Text, DateTimeOffset At, bool IsMine);

/// <summary>A supply alert sent to a child's family (Milestone 1.3, task 5): what to bring, and when the centre asked, in its own time.</summary>
public sealed record FamilySupplyAlert(Guid EntryId, string Text, DateTimeOffset AskedAt);

/// <summary>
/// The thin parent view (Milestone 1.1, task 6): the children a signed-in parent is a guardian
/// of, and nothing else. A parent sees a child only when all of these hold:
/// they hold the parent role in the organisation they are signed in to; their account is linked
/// to a contact of that organisation; and that contact is the child's guardian and isn't marked
/// "may not pick up". The last rule keeps a guardian under, for example, a court order away from
/// the child's records until a director decides otherwise (STATUS, "Waiting on Ravni").
/// Other contacts, pickup lists and notes are never shown here.
/// </summary>
public sealed class FamilyService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, ChildrenService children, PhotoLinks photoLinks,
    TimeProvider time, Classroom.ClassroomChanges? classroomChanges = null)
{
    /// <summary>True when the signed-in person is a parent in the current organisation.</summary>
    public bool IsParent() => AlagaClaims.RolesOf(currentUser.User).Any(r => r.Role == Role.Parent);

    public async Task<IReadOnlyList<FamilyChild>> LoadMyChildrenAsync(CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId: null, cancellationToken);
        return links
            .Select(ToFamilyChild)
            .OrderBy(c => c.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>One of the parent's children, or null when it isn't theirs to see.</summary>
    public async Task<FamilyChild?> LoadMyChildAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        return links.Count == 0 ? null : ToFamilyChild(links[0]);
    }

    /// <summary>The days whose report was sent for one of the parent's children, latest first: the last 60.</summary>
    public async Task<IReadOnlyList<DateOnly>> SentReportDaysAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if ((await MyLinksAsync(childId, cancellationToken)).Count == 0)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.ReportSends.AsNoTracking()
            .Where(s => s.ChildId == childId)
            .Select(s => s.Date)
            .Distinct()
            .OrderByDescending(d => d)
            .Take(60)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// One day's report for one of the parent's children, as it stands now, or null when it isn't
    /// theirs to see or that day's report wasn't sent. Who recorded each entry isn't shown.
    /// </summary>
    public async Task<FamilyReport?> ReportAsync(Guid childId, DateOnly date, CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        if (links.Count == 0)
        {
            return null;
        }
        var child = links[0].Child;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // The report is the centre's that sent it: a child who has since moved to another centre
        // (Milestone 4.3, task 3) still sees the old centre's days as that centre recorded them.
        var sentFrom = await db.ReportSends.AsNoTracking()
            .Where(s => s.ChildId == childId && s.Date == date)
            .OrderByDescending(s => s.SentAtUtc)
            .Select(s => s.CentreId)
            .FirstOrDefaultAsync(cancellationToken);
        if (sentFrom == Guid.Empty)
        {
            return null;
        }
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == sentFrom).Select(c => new { c.Name, c.TimeZoneId }).SingleAsync(cancellationToken);
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var (from, until) = Attendance.AttendanceService.DayInUtc(date, zone);
        var entries = await Reports.ReportService.EntriesOfAsync(db, sentFrom, childId, from, until, cancellationToken);
        var photos = await SharedPhotosAsync(db, child, from, until, cancellationToken);
        return new FamilyReport(
            childId, child.DisplayName, centre.Name, date, zone, Alaga.Ratios.DailyReport.ForFamily(entries),
            photos.OrderBy(p => p.TakenAt).ToList());
    }

    /// <summary>
    /// The day so far of one of the parent's children, at the centre they go to now, or null when
    /// the child isn't theirs to see. <see cref="FamilyTodayWatch"/> tells an open page when it changes.
    /// </summary>
    public async Task<FamilyToday?> TodayAsync(Guid childId, CancellationToken cancellationToken = default) =>
        await MyLinkAsync(childId, cancellationToken) is { } link ? await TodayAsync(link, cancellationToken) : null;

    /// <param name="link">The parent's own link to the child (<see cref="MyLinkAsync"/>).</param>
    internal async Task<FamilyToday> TodayAsync(ChildContact link, CancellationToken cancellationToken)
    {
        var child = link.Child;
        var date = CentreTime.DayAt(time.GetUtcNow(), child.Centre.TimeZoneId);
        var zone = CentreTime.Zone(child.Centre.TimeZoneId);
        var (from, until) = Attendance.AttendanceService.DayInUtc(date, zone);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var attendance = await Attendance.AttendanceService.EventsOfAsync(db, child.CentreId, child.Id, from, until, cancellationToken);
        var entries = await Reports.ReportService.EntriesOfAsync(db, child.CentreId, child.Id, from, until, cancellationToken);
        var doses = await db.MedicationDoses.AsNoTracking()
            .Where(d => d.ChildId == child.Id && d.GivenAtUtc >= from && d.GivenAtUtc < until)
            .Join(db.MedicationAuthorizations, d => d.AuthorizationId, m => m.Id, (d, m) => new FamilyDose(d.Id, d.GivenAtUtc, m.Medication, m.Amount))
            .ToListAsync(cancellationToken);
        var photos = await SharedPhotosAsync(db, child, from, until, cancellationToken);
        var notices = await Attendance.AttendanceNoticeService.StandingAsync(db, child.CentreId, date, date, cancellationToken, child.Id);
        var calendar = await CentreCalendars.CalendarService.OfAsync(db, child.CentreId, date, date, cancellationToken);
        return FamilyToday.Of(child.Id, child.CentreId, date, zone, attendance, entries, doses, photos, notices[child.Id], calendar.On(date, child.RoomId));
    }

    /// <summary>How far back a child's page lists photos; older ones are in each day's report.</summary>
    public static readonly TimeSpan PhotosShownFor = TimeSpan.FromDays(30);

    /// <summary>
    /// The photos of one of the parent's children that the family may see, taken in the last
    /// <see cref="PhotosShownFor"/>, latest first. Empty when the child isn't theirs to see.
    /// </summary>
    public async Task<IReadOnlyList<FamilyPhoto>> RecentPhotosAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        if (links.Count == 0)
        {
            return [];
        }
        var now = time.GetUtcNow();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await SharedPhotosAsync(db, links[0].Child, now - PhotosShownFor, now, cancellationToken);
    }

    /// <summary>
    /// The photos of <paramref name="child"/> taken between two instants that its family may see
    /// (<see cref="PhotoSharing"/>), latest first, each with a link made for the signed-in parent,
    /// and with this family's likes and comments.
    /// </summary>
    private async Task<List<FamilyPhoto>> SharedPhotosAsync(
        AlagaDbContext db, Child child, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken,
        Guid? photoId = null)
    {
        var query = db.Photos.AsNoTracking()
            // Any centre's: a child's photos go with them when they move (Milestone 4.3, task 3).
            .Where(p => p.TakenAtUtc >= from && p.TakenAtUtc < until)
            .Where(p => p.Tags.Any(t => t.ChildId == child.Id));
        if (photoId is { } id)
        {
            query = query.Where(p => p.Id == id);
        }
        var photos = await query
            .Select(p => new { p.Id, p.OrganisationId, p.TakenAtUtc, p.Caption, ChildIds = p.Tags.Select(t => t.ChildId).ToList() })
            .ToListAsync(cancellationToken);
        if (photos.Count == 0)
        {
            return [];
        }
        var withConsent = await PhotoConsents.GivenAsync(db, photos.SelectMany(p => p.ChildIds).Distinct().ToList(), cancellationToken);
        var shared = photos.Where(p => PhotoSharing.IsSharedWithFamilyOf(child.Id, p.ChildIds, withConsent)).ToList();
        var sharedIds = shared.Select(p => p.Id).ToList();

        // Only this child's family's likes and comments: other families in a group photo see theirs.
        var likes = await db.PhotoLikes.AsNoTracking()
            .Where(l => sharedIds.Contains(l.PhotoId) && l.ChildId == child.Id)
            .ToListAsync(cancellationToken);
        var comments = await db.PhotoComments.AsNoTracking()
            .Where(c => sharedIds.Contains(c.PhotoId) && c.ChildId == child.Id)
            .ToListAsync(cancellationToken);
        var me = AlagaClaims.UserIdOf(currentUser.User);
        var zone = CentreTime.Zone(child.Centre.TimeZoneId);
        return shared
            .OrderByDescending(p => p.TakenAtUtc).ThenBy(p => p.Id)
            .Select(p => new FamilyPhoto(
                p.Id, TimeZoneInfo.ConvertTime(p.TakenAtUtc, zone), p.Caption, photoLinks.For(currentUser.User, p.OrganisationId, p.Id),
                likes.Any(l => l.PhotoId == p.Id && l.UserId == me),
                likes.Where(l => l.PhotoId == p.Id).OrderBy(l => l.LikedAtUtc).Select(l => l.UserId == me ? "You" : l.Name).ToList(),
                comments.Where(c => c.PhotoId == p.Id).OrderBy(c => c.CommentedAtUtc).ThenBy(c => c.Id)
                    .Select(c => new FamilyPhotoComment(c.Name, c.Text, TimeZoneInfo.ConvertTime(c.CommentedAtUtc, zone), c.UserId == me))
                    .ToList()))
            .ToList();
    }

    /// <summary>
    /// The signed-in parent likes a photo of their child, or takes their like back (Milestone 1.4,
    /// task 4). Null when done; otherwise why not.
    /// </summary>
    public async Task<string?> LikeAsync(Guid childId, Guid photoId, bool like, CancellationToken cancellationToken = default)
    {
        if (await SharedPhotoForAsync(childId, photoId, cancellationToken) is not { } found)
        {
            return Words.Of(CantSeePhoto);
        }
        var (link, userId) = found;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var existing = await db.PhotoLikes.SingleOrDefaultAsync(l => l.PhotoId == photoId && l.ChildId == childId && l.UserId == userId, cancellationToken);
        if (like == (existing is not null))
        {
            return null;
        }
        if (existing is not null)
        {
            db.PhotoLikes.Remove(existing);
        }
        else
        {
            db.PhotoLikes.Add(new PhotoLike
            {
                Id = Guid.NewGuid(), OrganisationId = link.OrganisationId, PhotoId = photoId, ChildId = childId, UserId = userId,
                Name = Shorten(link.Contact.FullName, PhotoLike.MaxNameLength), LikedAtUtc = time.GetUtcNow(),
            });
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            // Liked twice at once, from two tabs: one like stands.
        }
        classroomChanges?.Publish(link.Child.CentreId);
        return null;
    }

    /// <summary>The signed-in parent comments on a photo of their child (Milestone 1.4, task 4). Null when done; otherwise why not.</summary>
    public async Task<string?> CommentAsync(Guid childId, Guid photoId, string? text, CancellationToken cancellationToken = default)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return Words.Of("Write a comment first.");
        }
        if (trimmed.Length > PhotoComment.MaxTextLength)
        {
            return Words.Of("The comment is too long. Keep it under {0} characters.", PhotoComment.MaxTextLength);
        }
        if (await SharedPhotoForAsync(childId, photoId, cancellationToken) is not { } found)
        {
            return Words.Of(CantSeePhoto);
        }
        var (link, userId) = found;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.PhotoComments.Add(new PhotoComment
        {
            Id = Guid.NewGuid(), OrganisationId = link.OrganisationId, PhotoId = photoId, ChildId = childId, UserId = userId,
            Name = Shorten(link.Contact.FullName, PhotoLike.MaxNameLength), Text = trimmed, CommentedAtUtc = time.GetUtcNow(),
        });
        await db.SaveChangesAsync(cancellationToken);
        classroomChanges?.Publish(link.Child.CentreId);
        return null;
    }

    private const string CantSeePhoto = "That photo isn't one you can see.";

    /// <summary>
    /// The parent's link to the child and their account, when the photo is one the parent may see
    /// now: of their child, shared under the consent rule. Any photo of the child counts, however
    /// old, since the parent may reach it from an old report.
    /// </summary>
    private async Task<(ChildContact Link, Guid UserId)?> SharedPhotoForAsync(Guid childId, Guid photoId, CancellationToken cancellationToken)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        if (links.Count == 0 || AlagaClaims.UserIdOf(currentUser.User) is not { } userId)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var photos = await SharedPhotosAsync(db, links[0].Child, DateTimeOffset.MinValue, DateTimeOffset.MaxValue, cancellationToken, photoId);
        return photos.Count == 0 ? null : (links[0], userId);
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..max];

    /// <summary>
    /// The family's answer about photos of one of the parent's children, as it stands (Milestone
    /// 1.4, task 1): what the parent's page says about it. Null when the child isn't theirs to see.
    /// </summary>
    public async Task<string?> PhotoConsentTextAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        if (links.Count == 0)
        {
            return null;
        }
        var child = links[0].Child;
        var name = string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var answer = await db.PhotoConsents.AsNoTracking()
            .Where(c => c.ChildId == childId)
            .OrderByDescending(c => c.RecordedAtUtc).ThenByDescending(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return answer switch
        {
            null => Words.Of("Not recorded yet, so the centre doesn't share photos of {0}. Tell the director if you agree to photos.", name),
            { IsGiven: true } => Words.Of("Agreed by {0}: photos of {1} may be shared with the families of the children in them.", answer.GivenBy, name),
            _ => Words.Of("Declined by {0}: photos of {1} aren't shared.", answer.GivenBy, name),
        };
    }

    /// <summary>How far back a child's page lists supply alerts.</summary>
    public static readonly TimeSpan SupplyAlertsShownFor = TimeSpan.FromDays(7);

    /// <summary>
    /// The supply alerts sent for one of the parent's children in the last
    /// <see cref="SupplyAlertsShownFor"/>, latest first, as they stand: an alert since corrected
    /// shows as corrected, and one since removed doesn't show. Empty when the child isn't theirs to see.
    /// </summary>
    public async Task<IReadOnlyList<FamilySupplyAlert>> SupplyAlertsAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        var links = await MyLinksAsync(childId, cancellationToken);
        if (links.Count == 0)
        {
            return [];
        }
        var zone = CentreTime.Zone(links[0].Child.Centre.TimeZoneId);
        var since = time.GetUtcNow() - SupplyAlertsShownFor;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var alerts = await db.ReportEntries.AsNoTracking()
            .Where(e => e.ChildId == childId && e.Kind == Alaga.Ratios.ReportEntryKind.SupplyAlert)
            .Where(e => db.SupplyAlertSends.Any(s => s.ReportEntryId == e.Id && s.SentAtUtc >= since))
            .Where(e => !db.ReportEntries.Any(r => r.ReplacesEntryId == e.Id))
            .ToListAsync(cancellationToken);
        return alerts
            .Select(e => e.ToRecord())
            .OrderByDescending(e => e.OccurredAtUtc)
            .Select(e => new FamilySupplyAlert(e.Id, Alaga.Shared.Reports.ReportWords.Describe(e, zone), TimeZoneInfo.ConvertTime(e.OccurredAtUtc, zone)))
            .ToList();
    }

    /// <summary>
    /// The signed-in parent's guardian link to the child, with the child and their centre, or null
    /// when the child isn't theirs to see (the rule in this class's summary).
    /// </summary>
    internal async Task<ChildContact?> MyLinkAsync(Guid childId, CancellationToken cancellationToken) =>
        (await MyLinksAsync(childId, cancellationToken)).FirstOrDefault();

    internal async Task<List<ChildContact>> MyLinksAsync(Guid? childId, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        if (!IsParent() || AlagaClaims.UserIdOf(user) is not { } userId)
        {
            return [];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        // The context is scoped to the organisation the parent is signed in to, so a contact of
        // another organisation never matches, even for the same account.
        var query = db.ChildContacts.AsNoTracking()
            .Where(l => l.Contact.UserId == userId && l.IsGuardian && l.Pickup != PickupPermission.MayNotPickUp);
        if (childId is { } id)
        {
            query = query.Where(l => l.ChildId == id);
        }
        var links = await query
            .Include(l => l.Contact)
            .Include(l => l.Child).ThenInclude(c => c.Centre)
            .Include(l => l.Child).ThenInclude(c => c.Room)
            .Include(l => l.Child).ThenInclude(c => c.HealthAlerts)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
        // A child linked to the parent twice (two contact records) shows once.
        return links.GroupBy(l => l.ChildId).Select(g => g.First()).ToList();
    }

    private FamilyChild ToFamilyChild(ChildContact link)
    {
        var child = link.Child;
        var alerts = child.HealthAlerts
            .OrderByDescending(a => a.IsSevere)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new AlertRow(a.Id, a.Kind, a.Name, a.IsSevere, a.Instructions))
            .ToList();
        return new FamilyChild(
            child.Id, child.DisplayName, child.FirstName, child.LastName,
            ChildRules.AgeText(child.DateOfBirth, children.TodayAt(child.Centre.TimeZoneId)), child.DateOfBirth, child.StartDate,
            child.Centre.Name, child.Room?.Name, link.Relationship,
            photoLinks.For(currentUser.User, child.OrganisationId, child.ProfilePhotoId),
            ChildrenService.BadgesFor(alerts.Select(a => (a.Name, a.IsSevere, a.Kind))),
            alerts, child.Centre.Province);
    }
}
