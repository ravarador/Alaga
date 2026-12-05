using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Incidents;

/// <summary>
/// Incident reports (Milestone 1.6, task 1). The centre's staff who see children there, and its
/// classroom tablets once a staff member unlocks them, log a report about a child checked in on
/// the day it happened. The child's record shows the reports to staff who see children at the
/// centre, and a director (or the owner or a regional manager) corrects one until the family signs
/// it (task 2). Reports go through the tenant-scoped context, so they stay in the organisation and
/// every change, a correction included, is in the audit log with what it was before. Reports need a
/// connection, so the tablet waits for the answer (docs/design/phase-1-spike.md, section 3).
/// </summary>
public sealed class IncidentService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null)
{
    public const string CantLog = "You can't log incident reports at this centre.";

    public const string NotFound = "That incident report isn't here.";

    public const string OnlyManagers = "Only a director can correct an incident report.";

    /// <summary>Stores an incident report the tablet sent. Null when stored, now or before; otherwise why not.</summary>
    public async Task<string?> RecordAsync(Guid centreId, IncidentRecord input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var user = currentUser.User;
        if (!ChildrenAccess.CanSee(user, centreId) && TabletClaims.CentreIdOf(user) != centreId)
        {
            return CantLog;
        }

        var incident = IncidentRules.Tidy(input) with { RecordedBy = null };
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == incident.Id, cancellationToken) is { } stored)
        {
            return Same(stored, centreId, incident) ? null : "Another incident report was already stored with this id.";
        }

        var now = time.GetUtcNow();
        if (await CheckAsync(db, centreId, incident, now, cancellationToken) is { } problem)
        {
            return problem;
        }

        var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == centreId, cancellationToken);
        db.Incidents.Add(new Incident
        {
            Id = incident.Id,
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            ChildId = incident.ChildId,
            OccurredAtUtc = incident.OccurredAtUtc,
            Location = incident.Location,
            WhatHappened = incident.WhatHappened,
            Injury = incident.Injury,
            FirstAid = incident.FirstAid,
            WhoWasTold = incident.WhoWasTold,
            RecordedAtUtc = now,
            RecordedByUserId = AlagaClaims.UserIdOf(user),
            TabletId = TabletClaims.TabletIdOf(user),
            RecordedByStaffMemberId = TabletClaims.StaffMemberIdOf(user),
            RecordedByName = await NameOfAsync(db, cancellationToken),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: SQL Server's duplicate-key error. The same report arrived twice at once and the
            // other send stored it first; or the id belongs to a report this organisation can't see.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            var other = await again.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == incident.Id, cancellationToken);
            return other is not null && Same(other, centreId, incident) ? null : "Another incident report was already stored with this id.";
        }
        changes?.Publish(centreId);
        return null;
    }

    /// <summary>
    /// A child's incident reports, newest first, for the child's record; null when the signed-in
    /// person doesn't see children at the child's centre.
    /// </summary>
    public async Task<IncidentList?> ForChildAsync(Guid childId, CancellationToken cancellationToken = default)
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
        var incidents = await db.Incidents.AsNoTracking()
            .Where(i => i.ChildId == childId)
            .OrderByDescending(i => i.OccurredAtUtc).ThenByDescending(i => i.RecordedAtUtc)
            .Select(i => new IncidentView(
                i.Id, i.OccurredAtUtc, i.Location, i.WhatHappened, i.Injury, i.FirstAid, i.WhoWasTold,
                i.RecordedByName, i.RecordedAtUtc, i.CorrectedByName, i.CorrectedAtUtc))
            .ToListAsync(cancellationToken);
        return new IncidentList(
            ChildrenAccess.CanManage(currentUser.User, child.CentreId), TimeZoneInfo.FindSystemTimeZoneById(child.TimeZoneId), incidents);
    }

    /// <summary>
    /// A director corrects a report: what it says, and when it happened, in the centre's local
    /// time. Null when saved, or when nothing changed; otherwise why not. The audit log keeps what
    /// it said before.
    /// </summary>
    public async Task<string?> CorrectAsync(Guid incidentId, IncidentCorrection correction, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(correction);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var incident = await db.Incidents.SingleOrDefaultAsync(i => i.Id == incidentId, cancellationToken);
        if (incident is null || !ChildrenAccess.CanSee(currentUser.User, incident.CentreId))
        {
            return NotFound;
        }
        if (!ChildrenAccess.CanManage(currentUser.User, incident.CentreId))
        {
            return OnlyManagers;
        }

        var zone = await ZoneOfAsync(db, incident.CentreId, cancellationToken);
        var local = correction.OccurredAtLocal;
        if (zone.IsInvalidTime(local))
        {
            return "That time doesn't exist on that day: the clocks went forward. Choose another time.";
        }
        // The form shows the time to the minute: the same minute keeps the time as logged.
        var logged = TimeZoneInfo.ConvertTime(incident.OccurredAtUtc, zone).DateTime;
        var occurredAtUtc = local == logged.AddTicks(-(logged.Ticks % TimeSpan.TicksPerMinute))
            ? incident.OccurredAtUtc
            : new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone), TimeSpan.Zero);
        var corrected = IncidentRules.Tidy(incident.ToRecord() with
        {
            OccurredAtUtc = occurredAtUtc,
            Location = correction.Location ?? "",
            WhatHappened = correction.WhatHappened ?? "",
            Injury = correction.Injury,
            FirstAid = correction.FirstAid,
            WhoWasTold = correction.WhoWasTold,
        });
        if (corrected == IncidentRules.Tidy(incident.ToRecord()))
        {
            return null;
        }
        var now = time.GetUtcNow();
        if (await CheckAsync(db, incident.CentreId, corrected, now, cancellationToken) is { } problem)
        {
            return problem;
        }

        incident.OccurredAtUtc = corrected.OccurredAtUtc;
        incident.Location = corrected.Location;
        incident.WhatHappened = corrected.WhatHappened;
        incident.Injury = corrected.Injury;
        incident.FirstAid = corrected.FirstAid;
        incident.WhoWasTold = corrected.WhoWasTold;
        incident.CorrectedAtUtc = now;
        incident.CorrectedByName = await NameOfAsync(db, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        changes?.Publish(incident.CentreId);
        return null;
    }

    /// <summary>The incident reports at a centre between two instants, in the order they happened, for the tablet's day.</summary>
    internal static async Task<List<IncidentRecord>> IncidentsInAsync(
        AlagaDbContext db, Guid centreId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var incidents = await db.Incidents.AsNoTracking()
            .Where(i => i.CentreId == centreId && i.OccurredAtUtc >= from && i.OccurredAtUtc < until)
            .OrderBy(i => i.OccurredAtUtc).ThenBy(i => i.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        return incidents.Select(i => i.ToRecord()).ToList();
    }

    /// <summary>What is wrong with a report, in words, or null when it can be stored.</summary>
    private static async Task<string?> CheckAsync(
        AlagaDbContext db, Guid centreId, IncidentRecord incident, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (IncidentRules.Check(incident) is { } problem)
        {
            return problem;
        }
        if (incident.OccurredAtUtc > now + AttendanceService.MaxClockAhead)
        {
            return "The incident's time is later than now. Check the time, or the device's clock.";
        }
        var child = await db.Children.AsNoTracking()
            .Where(c => c.Id == incident.ChildId && c.CentreId == centreId)
            .Select(c => new { Name = string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName, c.Centre.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (child is null)
        {
            return "That child isn't at this centre.";
        }
        // An incident at the centre happens on a day the child was there.
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.TimeZoneId);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(incident.OccurredAtUtc, zone).DateTime);
        var (from, until) = AttendanceService.DayInUtc(day, zone);
        if ((await ReportService.CheckedInAsync(db, centreId, from, until, incident.ChildId, cancellationToken)).Count == 0)
        {
            return $"{child.Name} wasn't checked in on {day.ToString("MMMM d", System.Globalization.CultureInfo.InvariantCulture)}, so the incident can't be logged for that day.";
        }
        return null;
    }

    /// <summary>Who is logging or correcting: the staff member who unlocked the tablet, or the signed-in person.</summary>
    private async Task<string> NameOfAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        var name = TabletClaims.StaffMemberIdOf(user) is { } staffId
            ? await db.Staff.AsNoTracking().Where(s => s.Id == staffId).Select(s => s.FullName).SingleOrDefaultAsync(cancellationToken)
            : AlagaClaims.DisplayNameOf(user);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= Incident.MaxNameLength ? name : name[..Incident.MaxNameLength];
    }

    private static async Task<TimeZoneInfo> ZoneOfAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        TimeZoneInfo.FindSystemTimeZoneById(
            await db.Centres.AsNoTracking().Where(c => c.Id == centreId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken));

    private static bool Same(Incident stored, Guid centreId, IncidentRecord incident) =>
        stored.CentreId == centreId && stored.ToRecord() with { RecordedBy = null } == incident;
}

/// <summary>A child's incident reports as their record shows them, and whether the signed-in person may correct them.</summary>
public sealed record IncidentList(bool CanCorrect, TimeZoneInfo TimeZone, IReadOnlyList<IncidentView> Incidents);

/// <summary>One incident report on the child's record.</summary>
public sealed record IncidentView(
    Guid Id, DateTimeOffset OccurredAtUtc, string Location, string WhatHappened, string? Injury, string? FirstAid,
    string? WhoWasTold, string RecordedByName, DateTimeOffset RecordedAtUtc, string? CorrectedByName, DateTimeOffset? CorrectedAtUtc);

/// <summary>A director's correction of an incident report; <paramref name="OccurredAtLocal"/> is in the centre's time zone.</summary>
public sealed record IncidentCorrection(
    DateTime OccurredAtLocal, string? Location, string? WhatHappened, string? Injury, string? FirstAid, string? WhoWasTold);
