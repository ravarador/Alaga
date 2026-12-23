using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Children;

/// <summary>What a parent said about their child leaving with nobody from the pickup list: that they may, or that it has ended.</summary>
public sealed record LeavingRow(
    Guid Id, Guid ChildId, LeavingFor LeavesFor, bool IsGiven, TimeOnly? LeavesAt, string? How, string GivenBy,
    DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>
/// Children who leave for school, or on their own, with nobody from their pickup list (Alberta plan,
/// task 18): only while a parent's permission for it stands. The rule behind it is on
/// <see cref="LeavingPermission"/>.
/// </summary>
public static class LeavingRules
{
    /// <summary>Alaga's choice, so that a baby's page doesn't ask about school.</summary>
    public const int FromAgeInYears = 2;

    /// <summary>Whether a child's page offers it.</summary>
    public static bool IsOffered(DateOnly dateOfBirth, DateOnly today) => dateOfBirth.AddYears(FromAgeInYears) <= today;

    /// <summary>What is wrong with a permission to record, or nothing.</summary>
    /// <param name="opensAt">The centre's opening time, if it has one; the time must fall within the opening hours.</param>
    public static IReadOnlyList<string> Check(TimeOnly? leavesAt, string? how, string? givenBy, TimeOnly? opensAt, TimeOnly? closesAt)
    {
        var problems = new List<string>();
        if (leavesAt is not { } at)
        {
            problems.Add(Words.Of("Enter the time the parent allowed."));
        }
        else if (opensAt is { } opens && closesAt is { } closes && opens < closes && (at < opens || at > closes))
        {
            problems.Add(Words.Of("The time must be within the centre's opening hours, {0} to {1}.", UsualWeekRules.Time(opens), UsualWeekRules.Time(closes)));
        }
        if (how?.Trim().Length > LeavingPermission.MaxHowLength)
        {
            problems.Add(Words.Of("What staff should know can be at most {0} characters.", LeavingPermission.MaxHowLength));
        }
        problems.AddRange(CheckGivenBy(givenBy));
        return problems;
    }

    /// <summary>What is wrong with the words for who in the family said so, or nothing.</summary>
    public static IReadOnlyList<string> CheckGivenBy(string? givenBy) => givenBy?.Trim() switch
    {
        null or "" => [Words.Of("Enter who in the family said so, and how.")],
        { Length: > LeavingPermission.MaxNameLength } => [Words.Of("Who said so can be at most {0} characters.", LeavingPermission.MaxNameLength)],
        _ => [],
    };

    /// <summary>
    /// The permission of one kind that stands: the last one recorded, unless it says it has ended.
    /// With a moment, the one that stood then.
    /// </summary>
    public static LeavingRow? Standing(IEnumerable<LeavingRow> rows, LeavingFor leavesFor, DateTimeOffset? atUtc = null) =>
        rows.Where(r => r.LeavesFor == leavesFor && (atUtc is not { } at || r.RecordedAtUtc <= at))
            .OrderByDescending(r => r.RecordedAtUtc).ThenByDescending(r => r.Id)
            .FirstOrDefault() is { IsGiven: true } standing ? standing : null;

    /// <summary>Every permission of a child that stands, for school first.</summary>
    public static IReadOnlyList<LeavingRow> Standing(IReadOnlyCollection<LeavingRow> rows) =>
        Enum.GetValues<LeavingFor>().Select(leavesFor => Standing(rows, leavesFor)).OfType<LeavingRow>().ToList();

    /// <summary>
    /// Why a child's leaving can't be stored, or null when a parent allowed it. The permission may be
    /// the one that stood when the child left or the one that stands now: a tablet that was offline
    /// sends an entry late, and one whose clock is a little behind can send it from just before the
    /// permission was recorded.
    /// </summary>
    /// <param name="rows">Everything recorded for the child at the centre.</param>
    public static string? Refuse(IReadOnlyCollection<LeavingRow> rows, LeavingFor leavesFor, string childName, DateTimeOffset leftAtUtc, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(zone);
        var allowed = new[] { Standing(rows, leavesFor, leftAtUtc), Standing(rows, leavesFor) }.OfType<LeavingRow>().ToList();
        if (allowed.Count == 0)
        {
            return leavesFor == LeavingFor.School
                ? Words.Of("No parent has allowed {0} to leave for school. A director records it on the child's page.", childName)
                : Words.Of("No parent has allowed {0} to leave on their own. A director records it on the child's page.", childName);
        }
        var local = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(leftAtUtc, zone).DateTime);
        return leavesFor == LeavingFor.School || allowed.Any(a => local >= a.LeavesAt)
            ? null
            : Words.Of("{0} may leave on their own only from {1}.", childName, UsualWeekRules.Time(allowed[^1].LeavesAt!.Value));
    }

    /// <summary>What was allowed, or that it ended: "Leaves for school at about 8:20 AM", or "No longer leaves for school".</summary>
    public static string Describe(LeavingRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row switch
        {
            { IsGiven: true, LeavesAt: { } at } => LeavingWords.Allowed(row.LeavesFor, at),
            { LeavesFor: LeavingFor.School } => Words.Of("No longer leaves for school"),
            _ => Words.Of("May no longer leave on their own"),
        };
    }
}

/// <summary>What a child's page shows about them leaving for school or on their own.</summary>
/// <param name="IsOffered">Whether the page asks about it for a child this age.</param>
/// <param name="Standing">The permissions that stand now, for school first.</param>
/// <param name="History">Everything recorded at the child's centre, the last first.</param>
public sealed record ChildLeaving(
    Guid ChildId, string ChildName, bool CanManage, bool IsOffered, string TimeZoneId, IReadOnlyList<LeavingRow> Standing, IReadOnlyList<LeavingRow> History);

/// <summary>
/// Parents' permissions for a child to leave for school or on their own (Alberta plan, task 18).
/// Everyone who sees a child's record sees them (<see cref="ChildrenAccess"/>); managers record what a
/// parent said. Rows go through the tenant-scoped context, so they stay in the organisation and land
/// in the audit log. The centre's tablets hear of a new one at once.
/// </summary>
public sealed class LeavingPermissionService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null)
{
    public const string NotFound = "That child wasn't found.";

    public const string NotAllowed = "Only the centre's director or owner can record what a parent allowed.";

    /// <summary>What the child's page shows, or null when the child isn't the person's to see.</summary>
    public async Task<ChildLeaving?> ForAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await ChildAsync(db, childId, cancellationToken) is not { } child)
        {
            return null;
        }
        var rows = await OfChildAsync(db, child.CentreId, childId, cancellationToken);
        return new ChildLeaving(
            child.Id, child.Name, ChildrenAccess.CanManage(currentUser.User, child.CentreId),
            LeavingRules.IsOffered(child.DateOfBirth, CentreTime.DayAt(time.GetUtcNow(), child.TimeZoneId)),
            child.TimeZoneId, LeavingRules.Standing(rows), rows);
    }

    /// <summary>Records that a parent allows it. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AllowAsync(
        Guid childId, LeavingFor leavesFor, TimeOnly? leavesAt, string? how, string? givenBy, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await ChildAsync(db, childId, cancellationToken) is not { } child)
        {
            return [Words.Of(NotFound)];
        }
        if (!ChildrenAccess.CanManage(currentUser.User, child.CentreId))
        {
            return [Words.Of(NotAllowed)];
        }
        var problems = LeavingRules.Check(leavesAt, how, givenBy, child.IsOpen24Hours ? null : child.OpensAt, child.IsOpen24Hours ? null : child.ClosesAt);
        if (problems.Count > 0)
        {
            return problems;
        }
        await RecordAsync(db, child, leavesFor, true, leavesAt, string.IsNullOrWhiteSpace(how) ? null : how.Trim(), givenBy!.Trim(), cancellationToken);
        return [];
    }

    /// <summary>Records that a permission has ended. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> EndAsync(Guid childId, LeavingFor leavesFor, string? givenBy, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await ChildAsync(db, childId, cancellationToken) is not { } child)
        {
            return [Words.Of(NotFound)];
        }
        if (!ChildrenAccess.CanManage(currentUser.User, child.CentreId))
        {
            return [Words.Of(NotAllowed)];
        }
        var problems = LeavingRules.CheckGivenBy(givenBy);
        if (problems.Count > 0)
        {
            return problems;
        }
        // A second tap, or someone else, ended it already: there is nothing left to end.
        if (LeavingRules.Standing(await OfChildAsync(db, child.CentreId, childId, cancellationToken), leavesFor) is not null)
        {
            await RecordAsync(db, child, leavesFor, false, null, null, givenBy!.Trim(), cancellationToken);
        }
        return [];
    }

    /// <summary>The permissions that stand now at a centre, by child, for its tablets.</summary>
    internal static async Task<ILookup<Guid, LeavingRow>> StandingAtAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var rows = await Rows(db.LeavingPermissions.Where(p => p.CentreId == centreId)).ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.ChildId)
            .SelectMany(g => LeavingRules.Standing(g.ToList()))
            .ToLookup(r => r.ChildId);
    }

    /// <summary>Everything recorded for a child at a centre, the last first.</summary>
    internal static async Task<IReadOnlyList<LeavingRow>> OfChildAsync(AlagaDbContext db, Guid centreId, Guid childId, CancellationToken cancellationToken) =>
        await Rows(db.LeavingPermissions.Where(p => p.CentreId == centreId && p.ChildId == childId)).ToListAsync(cancellationToken);

    private static IQueryable<LeavingRow> Rows(IQueryable<LeavingPermission> permissions) => permissions
        .AsNoTracking()
        .OrderByDescending(p => p.RecordedAtUtc).ThenByDescending(p => p.Id)
        .Select(p => new LeavingRow(p.Id, p.ChildId, p.LeavesFor, p.IsGiven, p.LeavesAt, p.How, p.GivenBy, p.RecordedAtUtc, p.RecordedByName));

    private async Task RecordAsync(
        AlagaDbContext db, ChildRow child, LeavingFor leavesFor, bool isGiven, TimeOnly? leavesAt, string? how, string givenBy, CancellationToken cancellationToken)
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User) is { Length: > 0 } shown ? shown : "Someone";
        db.LeavingPermissions.Add(new LeavingPermission
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            CentreId = child.CentreId,
            ChildId = child.Id,
            LeavesFor = leavesFor,
            IsGiven = isGiven,
            LeavesAt = leavesAt,
            How = how,
            GivenBy = givenBy,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = name[..Math.Min(name.Length, LeavingPermission.MaxNameLength)],
        });
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(child.CentreId);
    }

    private sealed record ChildRow(
        Guid Id, Guid OrganisationId, Guid CentreId, string Name, DateOnly DateOfBirth, string TimeZoneId, TimeOnly? OpensAt, TimeOnly? ClosesAt, bool IsOpen24Hours);

    private async Task<ChildRow?> ChildAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken)
    {
        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == childId)
            .Select(c => new ChildRow(c.Id, c.OrganisationId, c.CentreId,
                (string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName) + " " + c.LastName,
                c.DateOfBirth, c.Centre.TimeZoneId, c.Centre.OpensAt, c.Centre.ClosesAt, c.Centre.IsOpen24Hours))
            .SingleOrDefaultAsync(cancellationToken);
        return child is not null && ChildrenAccess.CanSee(currentUser.User, child.CentreId) ? child : null;
    }
}
