using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Shared.Children;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Photos;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Family;

/// <summary>One of a parent's children, as the parent's own pages show them.</summary>
public sealed record FamilyChild(
    Guid Id, string DisplayName, string FirstName, string LastName, string AgeText, DateOnly DateOfBirth, DateOnly? StartDate,
    string CentreName, string? RoomName, string Relationship, string? PhotoUrl,
    IReadOnlyList<HealthBadge> Badges, IReadOnlyList<AlertRow> Alerts);

/// <summary>One day's daily report as a child's guardians see it once it was sent (Milestone 1.3, task 4).</summary>
public sealed record FamilyReport(
    Guid ChildId, string ChildName, string CentreName, DateOnly Date, TimeZoneInfo TimeZone, IReadOnlyList<Alaga.Ratios.ReportEntryRecord> Entries,
    IReadOnlyList<FamilyPhoto> Photos);

/// <summary>
/// A room photo a family may see (Milestone 1.4, task 3): when it was taken, in the centre's
/// time, its caption, and a link made for the signed-in parent that works for 15 minutes. The
/// other children in it aren't named.
/// </summary>
public sealed record FamilyPhoto(Guid Id, DateTimeOffset TakenAt, string? Caption, string? Url);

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
    TimeProvider time)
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
        if (!await db.ReportSends.AnyAsync(s => s.ChildId == childId && s.Date == date, cancellationToken))
        {
            return null;
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.Centre.TimeZoneId);
        var (from, until) = Attendance.AttendanceService.DayInUtc(date, zone);
        var entries = (await Reports.ReportService.EntriesInAsync(db, child.CentreId, from, until, cancellationToken))
            .Where(e => e.ChildId == childId)
            .Select(e => e with { RecordedBy = null });
        var photos = await SharedPhotosAsync(db, child, from, until, cancellationToken);
        return new FamilyReport(
            childId, child.DisplayName, child.Centre.Name, date, zone, Alaga.Ratios.DailyReport.Current(entries),
            photos.OrderBy(p => p.TakenAt).ToList());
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
    /// (<see cref="PhotoSharing"/>), latest first, each with a link made for the signed-in parent.
    /// </summary>
    private async Task<List<FamilyPhoto>> SharedPhotosAsync(
        AlagaDbContext db, Child child, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var photos = await db.Photos.AsNoTracking()
            .Where(p => p.CentreId == child.CentreId && p.TakenAtUtc >= from && p.TakenAtUtc < until)
            .Where(p => p.Tags.Any(t => t.ChildId == child.Id))
            .Select(p => new { p.Id, p.OrganisationId, p.TakenAtUtc, p.Caption, ChildIds = p.Tags.Select(t => t.ChildId).ToList() })
            .ToListAsync(cancellationToken);
        if (photos.Count == 0)
        {
            return [];
        }
        var withConsent = await PhotoConsents.GivenAsync(db, photos.SelectMany(p => p.ChildIds).Distinct().ToList(), cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.Centre.TimeZoneId);
        return photos
            .Where(p => PhotoSharing.IsSharedWithFamilyOf(child.Id, p.ChildIds, withConsent))
            .OrderByDescending(p => p.TakenAtUtc).ThenBy(p => p.Id)
            .Select(p => new FamilyPhoto(p.Id, TimeZoneInfo.ConvertTime(p.TakenAtUtc, zone), p.Caption, photoLinks.For(currentUser.User, p.OrganisationId, p.Id)))
            .ToList();
    }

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
            null => $"Not recorded yet, so the centre doesn't share photos of {name}. Tell the director if you agree to photos.",
            { IsGiven: true } => $"Agreed by {answer.GivenBy}: photos of {name} may be shared with the families of the children in them.",
            _ => $"Declined by {answer.GivenBy}: photos of {name} aren't shared.",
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
        var zone = TimeZoneInfo.FindSystemTimeZoneById(links[0].Child.Centre.TimeZoneId);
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

    private async Task<List<ChildContact>> MyLinksAsync(Guid? childId, CancellationToken cancellationToken)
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
            ChildRules.AgeText(child.DateOfBirth, children.Today()), child.DateOfBirth, child.StartDate,
            child.Centre.Name, child.Room?.Name, link.Relationship,
            photoLinks.For(currentUser.User, child.OrganisationId, child.ProfilePhotoId),
            ChildrenService.BadgesFor(alerts.Select(a => (a.Name, a.IsSevere, a.Kind))),
            alerts);
    }
}
