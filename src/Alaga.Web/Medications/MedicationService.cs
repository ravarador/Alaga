using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Medications;

/// <summary>
/// Medication authorizations (Milestone 1.6, task 4). A guardian who may see the child authorizes
/// the centre to give a medication on the family pages: the medication, the amount, the times of day
/// and the dates, signed by typing their name and ticking that they authorize it (O. Reg. 137/15,
/// s. 40(1)(d), read on e-Laws on Dec 5, 2026: written authorization from a parent, with a schedule
/// of the times and amounts). Staff who see children at the centre read the child's
/// authorizations on the office child page, and a director (or the owner or a regional manager) can
/// end one. Nothing else about an authorization ever changes. Everything goes through the
/// tenant-scoped context, so it stays in the organisation and is in the audit log.
/// </summary>
public sealed class MedicationService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time,
    FamilyService? family = null, ClassroomChanges? changes = null)
{
    public const string NotFound = "That medication authorization isn't here.";

    public const string OnlyManagers = "Only a director can end a medication authorization.";

    /// <summary>A child's medication page on the family pages.</summary>
    public static string FamilyMedicationsPath(Guid childId) => $"/app/family/{childId}/medications";

    /// <summary>A child's authorizations as their guardian sees them, with the centre's day; null when the child isn't theirs.</summary>
    public async Task<FamilyMedications?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        var child = link.Child;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.Centre.TimeZoneId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var rows = await db.MedicationAuthorizations.AsNoTracking()
            .Where(m => m.ChildId == childId)
            .ToListAsync(cancellationToken);
        var today = TodayIn(zone);
        return new FamilyMedications(
            childId, ShortName(child), child.Centre.Name, today, zone,
            Ordered(rows.Select(m => ToView(m, zone)), today));
    }

    /// <summary>
    /// A guardian authorizes a medication. Null when stored; otherwise why not, in words for them.
    /// The authorization covers the child at their centre, in the centre's own time zone.
    /// </summary>
    public async Task<string?> AuthorizeAsync(
        Guid childId, MedicationAuthorizationInput input, string? typedName, bool authorizes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return "That child's medication isn't yours to authorize.";
        }
        var child = link.Child;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.Centre.TimeZoneId);
        var tidy = MedicationRules.Tidy(input);
        if (MedicationRules.Check(tidy, TodayIn(zone)) is { } problem)
        {
            return problem;
        }
        var name = typedName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return "Type your full name to sign.";
        }
        if (name.Length > MedicationAuthorization.MaxNameLength)
        {
            return $"The name is longer than {MedicationAuthorization.MaxNameLength} characters.";
        }
        if (!authorizes)
        {
            return "Tick the box to say you authorize the centre to give it.";
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        db.MedicationAuthorizations.Add(new MedicationAuthorization
        {
            Id = Guid.NewGuid(),
            OrganisationId = child.OrganisationId,
            CentreId = child.CentreId,
            ChildId = child.Id,
            Medication = tidy.Medication,
            Amount = tidy.Amount,
            Times = MedicationRules.FormatTimes(tidy.Times),
            Instructions = tidy.Instructions,
            StartsOn = tidy.StartsOn,
            EndsOn = tidy.EndsOn,
            AuthorizedAtUtc = time.GetUtcNow(),
            AuthorizedByName = name,
            AuthorizedByRelationship = Shorten(link.Relationship),
            AuthorizedByContactId = link.ContactId,
            AuthorizedByUserId = AlagaClaims.UserIdOf(currentUser.User),
        });
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(child.CentreId);
        return null;
    }

    /// <summary>
    /// A child's authorizations for the child's record, current first; null when the signed-in
    /// person doesn't see children at the child's centre.
    /// </summary>
    public async Task<MedicationList?> ForChildAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == childId)
            .Select(c => new { c.CentreId, c.Centre.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (child is null || !ChildrenAccess.CanSee(currentUser.User, child.CentreId))
        {
            return null;
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.TimeZoneId);
        var rows = await db.MedicationAuthorizations.AsNoTracking()
            .Where(m => m.ChildId == childId)
            .ToListAsync(cancellationToken);
        var today = TodayIn(zone);
        return new MedicationList(
            ChildrenAccess.CanManage(currentUser.User, child.CentreId), today, zone,
            Ordered(rows.Select(m => ToView(m, zone)), today));
    }

    /// <summary>A director ends an authorization: staff may give no more of it. Null when ended; otherwise why not.</summary>
    public async Task<string?> EndAsync(Guid authorizationId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var authorization = await db.MedicationAuthorizations.SingleOrDefaultAsync(m => m.Id == authorizationId, cancellationToken);
        if (authorization is null || !ChildrenAccess.CanSee(currentUser.User, authorization.CentreId))
        {
            return NotFound;
        }
        if (!ChildrenAccess.CanManage(currentUser.User, authorization.CentreId))
        {
            return OnlyManagers;
        }
        if (authorization.EndedAtUtc is not null)
        {
            return null;
        }
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A director" : name.Trim();
        authorization.EndedAtUtc = time.GetUtcNow();
        authorization.EndedByName = Shorten(name);
        authorization.EndedByUserId = AlagaClaims.UserIdOf(currentUser.User);
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(authorization.CentreId);
        return null;
    }

    private DateOnly TodayIn(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), zone).DateTime);

    private static MedicationView ToView(MedicationAuthorization m, TimeZoneInfo zone) => new(
        m.Id, m.Medication, m.Amount, MedicationRules.ParseTimes(m.Times), m.Instructions, m.StartsOn, m.EndsOn,
        m.AuthorizedByName, m.AuthorizedByRelationship, TimeZoneInfo.ConvertTime(m.AuthorizedAtUtc, zone),
        m.EndedAtUtc is { } ended ? TimeZoneInfo.ConvertTime(ended, zone) : null, m.EndedByName);

    /// <summary>Current ones first, then those still to start, then the rest, each latest first.</summary>
    private static List<MedicationView> Ordered(IEnumerable<MedicationView> views, DateOnly today) =>
        views
            .OrderBy(v => v.StateOn(today) switch { MedicationState.Current => 0, MedicationState.Upcoming => 1, _ => 2 })
            .ThenByDescending(v => v.StartsOn)
            .ThenByDescending(v => v.AuthorizedAt)
            .ToList();

    private static string? Shorten(string? text) =>
        text is null ? null : text.Length <= MedicationAuthorization.MaxNameLength ? text : text[..MedicationAuthorization.MaxNameLength];

    private static string ShortName(Child child) => string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName;
}

/// <summary>Where an authorization stands on a day.</summary>
public enum MedicationState
{
    /// <summary>Within its dates and not ended: staff may give it.</summary>
    Current,

    /// <summary>Its first day is still to come.</summary>
    Upcoming,

    /// <summary>Its last day has passed.</summary>
    Finished,

    /// <summary>A director ended it.</summary>
    Ended,
}

/// <summary>One medication authorization as the screens show it, with times in the centre's time zone.</summary>
public sealed record MedicationView(
    Guid Id, string Medication, string Amount, IReadOnlyList<TimeOnly> Times, string? Instructions, DateOnly StartsOn, DateOnly EndsOn,
    string AuthorizedByName, string? AuthorizedByRelationship, DateTimeOffset AuthorizedAt, DateTimeOffset? EndedAt, string? EndedByName)
{
    public MedicationState StateOn(DateOnly day) =>
        EndedAt is not null ? MedicationState.Ended
        : day < StartsOn ? MedicationState.Upcoming
        : day > EndsOn ? MedicationState.Finished
        : MedicationState.Current;

    /// <summary>"5 mL at 9:00 AM and 1:30 PM".</summary>
    public string ScheduleText => $"{Amount} at {MedicationRules.TimesText(Times)}";

    public string DatesText => MedicationRules.DatesText(StartsOn, EndsOn);

    /// <summary>"Ana Santos (Mother)".</summary>
    public string AuthorizedByText => AuthorizedByRelationship is { Length: > 0 } relationship ? $"{AuthorizedByName} ({relationship})" : AuthorizedByName;

    public static string StateText(MedicationState state) => state switch
    {
        MedicationState.Current => "Current",
        MedicationState.Upcoming => "Starts later",
        MedicationState.Finished => "Finished",
        _ => "Ended",
    };
}

/// <summary>A child's authorizations on the family pages.</summary>
public sealed record FamilyMedications(
    Guid ChildId, string ChildName, string CentreName, DateOnly Today, TimeZoneInfo TimeZone, IReadOnlyList<MedicationView> Authorizations);

/// <summary>A child's authorizations on the office child page, and whether the signed-in person may end them.</summary>
public sealed record MedicationList(bool CanEnd, DateOnly Today, TimeZoneInfo TimeZone, IReadOnlyList<MedicationView> Authorizations);
