using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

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
/// <remarks>
/// Task 5: staff log each dose on the classroom tablet against an authorization that covers the
/// day and isn't ended, for a child checked in that day; with none, a dose can't be logged. Doses
/// need a connection (docs/design/phase-1-spike.md, section 3), are never changed or deleted, and
/// show under their authorization on the family's page and the child's office page.
/// </remarks>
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
        var doses = await DosesOfAsync(db, childId, cancellationToken);
        var today = TodayIn(zone);
        return new FamilyMedications(
            childId, ShortName(child), child.Centre.Name, today, zone,
            Ordered(rows.Select(m => ToView(m, zone, doses[m.Id])), today));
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
            return Words.Of("That child's medication isn't yours to authorize.");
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
            return Words.Of("Type your full name to sign.");
        }
        if (name.Length > MedicationAuthorization.MaxNameLength)
        {
            return Words.Of("The name is longer than {0} characters.", MedicationAuthorization.MaxNameLength);
        }
        if (!authorizes)
        {
            return Words.Of("Tick the box to say you authorize the centre to give it.");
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
        var doses = await DosesOfAsync(db, childId, cancellationToken);
        var today = TodayIn(zone);
        return new MedicationList(
            ChildrenAccess.CanManage(currentUser.User, child.CentreId), today, zone,
            Ordered(rows.Select(m => ToView(m, zone, doses[m.Id])), today));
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

    private static MedicationView ToView(MedicationAuthorization m, TimeZoneInfo zone, IEnumerable<MedicationDose> doses) => new(
        m.Id, m.Medication, m.Amount, MedicationRules.ParseTimes(m.Times), m.Instructions, m.StartsOn, m.EndsOn,
        m.AuthorizedByName, m.AuthorizedByRelationship, TimeZoneInfo.ConvertTime(m.AuthorizedAtUtc, zone),
        m.EndedAtUtc is { } ended ? TimeZoneInfo.ConvertTime(ended, zone) : null, m.EndedByName,
        doses.OrderByDescending(d => d.GivenAtUtc)
            .Select(d => new DoseView(d.Id, TimeZoneInfo.ConvertTime(d.GivenAtUtc, zone), d.RecordedByName, d.Note))
            .ToList());

    private static async Task<ILookup<Guid, MedicationDose>> DosesOfAsync(AlagaDbContext db, Guid childId, CancellationToken cancellationToken) =>
        (await db.MedicationDoses.AsNoTracking().Where(d => d.ChildId == childId).ToListAsync(cancellationToken))
            .ToLookup(d => d.AuthorizationId);

    /// <summary>
    /// Stores a dose the tablet sent (task 5). Null when stored, now or before; otherwise why not.
    /// A dose needs an authorization of the child's that covers the day it was given and isn't
    /// ended, and the child checked in that day.
    /// </summary>
    public async Task<string?> RecordDoseAsync(Guid centreId, MedicationDoseRecord input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var user = currentUser.User;
        if (!ChildrenAccess.CanSee(user, centreId) && TabletClaims.CentreIdOf(user) != centreId)
        {
            return "You can't log medication at this centre.";
        }
        var dose = MedicationDoseRules.Tidy(input) with { RecordedBy = null };
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.MedicationDoses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == dose.Id, cancellationToken) is { } stored)
        {
            return SameDose(stored, centreId, dose) ? null : "Another dose was already stored with this id.";
        }
        var now = time.GetUtcNow();
        if (await CheckDoseAsync(db, centreId, dose, now, cancellationToken) is { } problem)
        {
            return problem;
        }

        var authorization = await db.MedicationAuthorizations.AsNoTracking().SingleAsync(m => m.Id == dose.AuthorizationId, cancellationToken);
        db.MedicationDoses.Add(new MedicationDose
        {
            Id = dose.Id,
            OrganisationId = authorization.OrganisationId,
            CentreId = centreId,
            ChildId = dose.ChildId,
            AuthorizationId = dose.AuthorizationId,
            GivenAtUtc = dose.GivenAtUtc,
            Note = dose.Note,
            RecordedAtUtc = now,
            RecordedByUserId = AlagaClaims.UserIdOf(user),
            TabletId = TabletClaims.TabletIdOf(user),
            RecordedByStaffMemberId = TabletClaims.StaffMemberIdOf(user),
            RecordedByName = await StaffNameAsync(db, cancellationToken),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: SQL Server's duplicate-key error. The same dose arrived twice at once and the
            // other send stored it first; or the id belongs to a dose this organisation can't see.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            var other = await again.MedicationDoses.AsNoTracking().SingleOrDefaultAsync(d => d.Id == dose.Id, cancellationToken);
            return other is not null && SameDose(other, centreId, dose) ? null : "Another dose was already stored with this id.";
        }
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>
    /// The medication the tablet may give on a day: each child's authorizations that cover it and
    /// aren't ended, and the doses already given that day.
    /// </summary>
    internal static async Task<(List<ClassroomMedication> Medications, List<MedicationDoseRecord> Doses)> DayAsync(
        AlagaDbContext db, Guid centreId, DateOnly day, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var authorizations = await db.MedicationAuthorizations.AsNoTracking()
            // The children at the centre now: an authorization goes with a child who moves to another
            // centre of the organisation (Milestone 4.3, task 3). Whether the new centre should ask the
            // family for a new one is a question for Ravni's advisor, listed in docs/STATUS.md.
            .Where(m => db.Children.Any(c => c.Id == m.ChildId && c.CentreId == centreId)
                && m.EndedAtUtc == null && m.StartsOn <= day && m.EndsOn >= day)
            .OrderBy(m => m.Medication).ThenBy(m => m.AuthorizedAtUtc)
            .ToListAsync(cancellationToken);
        var doses = await db.MedicationDoses.AsNoTracking()
            .Where(d => d.CentreId == centreId && d.GivenAtUtc >= from && d.GivenAtUtc < until)
            .OrderBy(d => d.GivenAtUtc).ThenBy(d => d.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        return (
            authorizations.Select(m => new ClassroomMedication(
                m.Id, m.ChildId, m.Medication, m.Amount, MedicationRules.ParseTimes(m.Times), m.Instructions)).ToList(),
            doses.Select(d => d.ToRecord()).ToList());
    }

    private static async Task<string?> CheckDoseAsync(
        AlagaDbContext db, Guid centreId, MedicationDoseRecord dose, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (MedicationDoseRules.Check(dose) is { } problem)
        {
            return problem;
        }
        if (dose.GivenAtUtc > now + AttendanceService.MaxClockAhead)
        {
            return "The dose's time is later than now. Check the time, or the device's clock.";
        }
        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == dose.ChildId && c.CentreId == centreId)
            .Select(c => new { Name = string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName, c.Centre.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (child is null)
        {
            return "That child isn't at this centre.";
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.TimeZoneId);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(dose.GivenAtUtc, zone).DateTime);
        var authorization = await db.MedicationAuthorizations.AsNoTracking()
            .SingleOrDefaultAsync(m => m.Id == dose.AuthorizationId && m.ChildId == dose.ChildId, cancellationToken);
        // O. Reg. 137/15, s. 40(1)(d): only with a parent's written authorization.
        if (authorization is null || !MedicationRules.CoversDay(authorization.StartsOn, authorization.EndsOn, authorization.EndedAtUtc is not null, day))
        {
            return $"No medication is authorized for {child.Name} on {day.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture)}: "
                + "give medication only with a guardian's written authorization.";
        }
        var (from, until) = AttendanceService.DayInUtc(day, zone);
        if ((await ReportService.CheckedInAsync(db, centreId, from, until, dose.ChildId, cancellationToken)).Count == 0)
        {
            return $"{child.Name} wasn't checked in on {day.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture)}, so a dose can't be logged for that day.";
        }
        return null;
    }

    private static bool SameDose(MedicationDose stored, Guid centreId, MedicationDoseRecord dose) =>
        stored.CentreId == centreId && stored.ToRecord() with { RecordedBy = null } == dose;

    /// <summary>Who gave it: the staff member who unlocked the tablet, or the signed-in person.</summary>
    private async Task<string> StaffNameAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        var name = TabletClaims.StaffMemberIdOf(user) is { } staffId
            ? await db.Staff.AsNoTracking().Where(s => s.Id == staffId).Select(s => s.FullName).SingleOrDefaultAsync(cancellationToken)
            : AlagaClaims.DisplayNameOf(user);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= MedicationDose.MaxNameLength ? name : name[..MedicationDose.MaxNameLength];
    }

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
    string AuthorizedByName, string? AuthorizedByRelationship, DateTimeOffset AuthorizedAt, DateTimeOffset? EndedAt, string? EndedByName,
    IReadOnlyList<DoseView>? GivenDoses = null)
{
    /// <summary>The doses given under it, latest first (task 5).</summary>
    public IReadOnlyList<DoseView> Doses => GivenDoses ?? [];

    public MedicationState StateOn(DateOnly day) =>
        EndedAt is not null ? MedicationState.Ended
        : day < StartsOn ? MedicationState.Upcoming
        : day > EndsOn ? MedicationState.Finished
        : MedicationState.Current;

    /// <summary>"5 mL at 9:00 AM and 1:30 PM".</summary>
    public string ScheduleText => Words.Of("{0} at {1}", Amount, MedicationRules.TimesText(Times));

    public string DatesText => MedicationRules.DatesText(StartsOn, EndsOn);

    /// <summary>"Ana Santos (Mother)".</summary>
    public string AuthorizedByText => AuthorizedByRelationship is { Length: > 0 } relationship ? $"{AuthorizedByName} ({relationship})" : AuthorizedByName;

    public static string StateText(MedicationState state) => state switch
    {
        MedicationState.Current => Alaga.Ratios.Localization.Words.Of("Current"),
        MedicationState.Upcoming => Alaga.Ratios.Localization.Words.Of("Starts later"),
        MedicationState.Finished => Alaga.Ratios.Localization.Words.Of("Finished"),
        _ => Alaga.Ratios.Localization.Words.Of("Ended"),
    };
}

/// <summary>One dose given, in the centre's time zone, and who gave it (task 5).</summary>
public sealed record DoseView(Guid Id, DateTimeOffset GivenAt, string GivenBy, string? Note)
{
    /// <summary>"Monday, December 7 at 9:05 AM, by Liam Fraser".</summary>
    public string Text => Alaga.Ratios.Localization.Words.Of("{0}, by {1}", Alaga.Ratios.Localization.Dates.Format(GivenAt, "dddd, MMMM d 'at' h:mm tt"), GivenBy);
}

/// <summary>A child's authorizations on the family pages.</summary>
public sealed record FamilyMedications(
    Guid ChildId, string ChildName, string CentreName, DateOnly Today, TimeZoneInfo TimeZone, IReadOnlyList<MedicationView> Authorizations);

/// <summary>A child's authorizations on the office child page, and whether the signed-in person may end them.</summary>
public sealed record MedicationList(bool CanEnd, DateOnly Today, TimeZoneInfo TimeZone, IReadOnlyList<MedicationView> Authorizations);
