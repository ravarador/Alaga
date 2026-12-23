using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Identity;
using Alaga.Web.Setup;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Menus;

/// <summary>A centre's list of allergies and food restrictions, and whether it is up.</summary>
/// <param name="Children">By room, then by name.</param>
/// <param name="NotOnList">Children whose individualized plan is for a severe allergy that their record doesn't have, so the list lacks it.</param>
public sealed record AllergyListView(
    Guid CentreId, string CentreName, string Province, string TimeZoneId, IReadOnlyList<AllergyListChild> Children,
    AllergyListPosted? Posted, IReadOnlyList<(Guid ChildId, string Name)> NotOnList)
{
    public string Fingerprint { get; } = AllergyListRules.Fingerprint(Children);

    public bool IsRequired => AllergyListRules.IsRequired(Province);

    public AllergyListStanding Standing => AllergyListRules.Standing(Children.Count, Fingerprint, Posted);

    /// <summary>
    /// Whether to tell the centre that the list is to do. Where the province doesn't ask for one, only a centre
    /// that has put one up hears that it is out of date.
    /// </summary>
    public bool IsToDo => AllergyListRules.IsToDo(Standing) && (IsRequired || Standing != AllergyListStanding.NotUp);

    public string StandingText => AllergyListWords.Standing(
        Standing, Posted is null ? null : TimeZoneInfo.ConvertTime(Posted.AtUtc, CentreTime.Zone(TimeZoneId)), Posted?.ByName);
}

/// <summary>
/// The list of allergies and food restrictions that a centre puts up in the kitchen and in each room (gaps in
/// the plan, task 10; <see cref="AllergyListRules"/>), for the people who enter its menu. It is made from the
/// children's records each time, so there is nothing else to keep up to date. A centre says when it is up, and
/// Alaga says when that one is out of date.
/// </summary>
public sealed class AllergyListService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string Path = "/app/menus/allergies";

    /// <summary>The page of one centre.</summary>
    public static string PathOf(Guid centreId) => $"{Path}?centre={centreId}";

    /// <summary>A centre's list; null when its menu isn't the person's to enter.</summary>
    public async Task<AllergyListView?> ForCentreAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId))
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await OfAsync(db, centreId, time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Says that the list is up in every place, or taken down when no child is on it any more. Returns what is
    /// wrong, or null.
    /// </summary>
    /// <param name="fingerprint">Of the list the person had in front of them: one that has changed since isn't the one to put up.</param>
    public async Task<string?> PutUpAsync(Guid centreId, string fingerprint, CancellationToken cancellationToken = default)
    {
        if (!SetupAccess.CanManageMenus(currentUser.User, centreId))
        {
            return Words.Of(MenuService.NotAllowed);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var now = time.GetUtcNow();
        if (await OfAsync(db, centreId, now, cancellationToken) is not { } list)
        {
            return Words.Of(MenuService.NotAllowed);
        }
        if (list.Fingerprint != fingerprint)
        {
            return Words.Of("The list changed while you had it open. Print it again, and put that one up.");
        }
        if (list.Standing is AllergyListStanding.UpToDate or AllergyListStanding.NothingToPutUp)
        {
            return null;
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User)?.Trim() is { Length: > 0 } shown ? shown : "Someone";
        db.AllergyListPostings.Add(new AllergyListPosting
        {
            Id = Guid.NewGuid(),
            OrganisationId = await db.Centres.Where(c => c.Id == centreId).Select(c => c.OrganisationId).SingleAsync(cancellationToken),
            CentreId = centreId,
            PostedAtUtc = now,
            PostedByName = name[..Math.Min(name.Length, AllergyListPosting.MaxNameLength)],
            Children = list.Children.Count,
            Fingerprint = list.Fingerprint,
        });
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>A centre's list as it is now. The caller has checked that the person may see it.</summary>
    public static async Task<AllergyListView?> OfAsync(AlagaDbContext db, Guid centreId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Province, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var today = CentreTime.DayAt(now, centre.TimeZoneId);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId
                && c.HealthAlerts.Any(a => a.Kind == HealthAlertKind.Allergy || a.Kind == HealthAlertKind.DietaryNeed))
            .Select(c => new
            {
                c.Id, c.FirstName, c.LastName, c.PreferredName, c.StartDate, RoomName = c.Room == null ? null : c.Room.Name,
                Alerts = c.HealthAlerts.Where(a => a.Kind == HealthAlertKind.Allergy || a.Kind == HealthAlertKind.DietaryNeed)
                    .Select(a => new { a.Kind, a.Name, a.IsSevere }).ToList(),
            })
            .ToListAsync(cancellationToken);
        var posted = await db.AllergyListPostings.AsNoTracking()
            .Where(p => p.CentreId == centreId)
            .OrderByDescending(p => p.PostedAtUtc)
            .Select(p => new AllergyListPosted(p.PostedAtUtc, p.PostedByName, p.Children, p.Fingerprint))
            .FirstOrDefaultAsync(cancellationToken);
        // The ministry's licensing manual, part 6: the list matches each child's individualized plan.
        var planned = await db.IndividualPlans.AsNoTracking()
            .Where(p => p.Child.CentreId == centreId && p.EndedAtUtc == null && p.SevereAllergy
                && !p.Child.HealthAlerts.Any(a => a.Kind == HealthAlertKind.Allergy && a.IsSevere))
            .Select(p => new { p.ChildId, p.Child.FirstName, p.Child.LastName, p.Child.StartDate })
            .ToListAsync(cancellationToken);
        return new AllergyListView(
            centreId, centre.Name, centre.Province, centre.TimeZoneId,
            children
                .Where(c => AllergyListRules.IsListed(c.StartDate, today))
                .Select(c => new AllergyListChild(
                    c.Id, NameOf(c.FirstName, c.LastName, c.PreferredName), c.RoomName, c.StartDate > today ? c.StartDate : null,
                    c.Alerts
                        .OrderByDescending(a => a.IsSevere)
                        .ThenBy(a => a.Kind)
                        .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(a => new ListedAllergy(a.Name, a.IsSevere, a.Kind == HealthAlertKind.DietaryNeed))
                        .ToList()))
                .OrderBy(c => c.RoomName is null)
                .ThenBy(c => c.RoomName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            posted,
            planned
                .Where(p => AllergyListRules.IsListed(p.StartDate, today))
                .Select(p => (p.ChildId, Name: $"{p.FirstName} {p.LastName}"))
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList());
    }

    /// <summary>"Madeleine (Maddie) Roy": the name in the child's file, and the one everybody calls.</summary>
    private static string NameOf(string firstName, string lastName, string? preferredName)
    {
        var goesBy = preferredName?.Trim();
        return string.IsNullOrEmpty(goesBy) || string.Equals(goesBy, firstName, StringComparison.CurrentCultureIgnoreCase)
            ? $"{firstName} {lastName}"
            : $"{firstName} ({goesBy}) {lastName}";
    }
}
