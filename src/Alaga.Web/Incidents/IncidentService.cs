using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Email;
using Alaga.Web.Family;
using Alaga.Web.Identity;
using Alaga.Web.Reports;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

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
/// <remarks>
/// Task 2: when a report is logged, the child's guardians are emailed (O. Reg. 137/15, s. 37, read
/// on e-Laws on Dec 5, 2026: the daily written record summarizes any incident affecting a child's
/// health, safety or well-being, and a parent is told), whatever their email settings. A guardian
/// reads it on the family pages and signs it by typing their name; a PDF of the report as signed is
/// made then and kept in the child's file, and the report is never changed afterwards.
/// </remarks>
public sealed class IncidentService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null,
    FamilyService? family = null, IEmailSender? email = null, IConfiguration? configuration = null, ILogger<IncidentService>? logger = null)
{
    public const string CantSee = "That child's incident reports aren't yours to see.";

    public const string SignedAlready = "The family signed this report, so it can't be corrected.";

    /// <summary>A report on the family pages.</summary>
    public static string FamilyIncidentPath(Guid childId, Guid incidentId) => $"/app/family/{childId}/incidents/{incidentId}";

    /// <summary>The signed PDF, for the family.</summary>
    public static string FamilyPdfPath(Guid childId, Guid incidentId) => FamilyIncidentPath(childId, incidentId) + "/pdf";

    /// <summary>The signed PDF, for the centre's staff.</summary>
    public static string OfficePdfPath(Guid incidentId) => $"/app/incidents/{incidentId}/pdf";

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
        await TellFamilyAsync(incident.Id, cancellationToken);
        return null;
    }

    /// <summary>
    /// Emails the child's guardians that a report was logged, with a link to read and sign it, and
    /// records how many it went to. An email that doesn't go out doesn't undo the report: the
    /// family still sees it on their page, and the office sees that it wasn't emailed.
    /// </summary>
    private async Task TellFamilyAsync(Guid incidentId, CancellationToken cancellationToken)
    {
        if (email is null)
        {
            return;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var incident = await db.Incidents.SingleAsync(i => i.Id == incidentId, cancellationToken);
        var child = await db.Children.AsNoTracking().Include(c => c.Centre).SingleAsync(c => c.Id == incident.ChildId, cancellationToken);
        var to = FamilyRecipient.Distinct((await ReportSending.FamilyEmailsAsync(db, [child.Id], FamilyEmail.Incident, cancellationToken))[child.Id]);
        var linkBase = configuration?[ScheduledReportSender.PublicBaseUrlSetting];
        var link = string.IsNullOrWhiteSpace(linkBase) ? null : linkBase.TrimEnd('/') + FamilyIncidentPath(child.Id, incident.Id);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(child.Centre.TimeZoneId);
        var sent = 0;
        foreach (var recipient in to)
        {
            try
            {
                await email.SendAsync(
                    Alaga.Web.Localization.Languages.In(recipient.Language, () => Email(recipient.Email, ShortName(child), child.Centre.Name, incident.ToRecord(), zone, link)),
                    cancellationToken);
                sent++;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger?.LogWarning(e, "An incident report email to a guardian of child {ChildId} didn't go out", child.Id);
            }
        }
        incident.FamilyEmailedAtUtc = time.GetUtcNow();
        incident.FamilyEmailCount = sent;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The email to a guardian: what happened, when, and the link to read the whole report and sign it.</summary>
    public static EmailMessage Email(string to, string childName, string centreName, IncidentRecord incident, TimeZoneInfo zone, string? link)
    {
        ArgumentNullException.ThrowIfNull(incident);
        var at = TimeZoneInfo.ConvertTime(incident.OccurredAtUtc, zone);
        var lines = new List<string>
        {
            Words.Of("{0} logged an incident involving {1} at {2}.", centreName, childName, Dates.Format(at, "h:mm tt 'on' dddd, MMMM d")),
            "",
            Words.Of("Where: {0}", incident.Location),
            Words.Of("What happened: {0}", incident.WhatHappened),
            Words.Of("Injury: {0}", incident.Injury ?? Words.Of("None")),
        };
        if (incident.FirstAid is not null)
        {
            lines.Add(Words.Of("First aid given: {0}", incident.FirstAid));
        }
        lines.Add("");
        lines.Add(link is null
            ? Words.Of("Please read the report and sign it: open Alaga and choose Incident reports on {0}'s page.", childName)
            : Words.Of("Please read the report and sign it in Alaga:"));
        return new EmailMessage(to, Words.Of("Incident report for {0}: please read and sign", childName), string.Join("\n", lines), link);
    }

    /// <summary>A child's incident reports as their guardian sees them, newest first; null when the child isn't theirs.</summary>
    public async Task<IReadOnlyList<FamilyIncident>?> ForFamilyAsync(Guid childId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(link.Child.Centre.TimeZoneId);
        var incidents = await db.Incidents.AsNoTracking()
            .Where(i => i.ChildId == childId)
            .OrderByDescending(i => i.OccurredAtUtc).ThenByDescending(i => i.RecordedAtUtc)
            .ToListAsync(cancellationToken);
        var withPdf = await PdfIdsAsync(db, incidents.Select(i => i.Id).ToList(), cancellationToken);
        return incidents.Select(i => ToFamily(i, link.Child, zone, withPdf.Contains(i.Id))).ToList();
    }

    /// <summary>One of a child's incident reports as their guardian sees it; null when it isn't theirs.</summary>
    public async Task<FamilyIncident?> ForFamilyAsync(Guid childId, Guid incidentId, CancellationToken cancellationToken = default) =>
        (await ForFamilyAsync(childId, cancellationToken))?.FirstOrDefault(i => i.Id == incidentId);

    /// <summary>
    /// A guardian signs a report by typing their name and saying they have read it. The PDF of the
    /// report as signed is made and kept in the same save. Null when signed; otherwise why not.
    /// </summary>
    public async Task<string?> SignAsync(Guid childId, Guid incidentId, string? typedName, bool haveRead, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is not { } link)
        {
            return Words.Of(CantSee);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var incident = await db.Incidents.SingleOrDefaultAsync(i => i.Id == incidentId && i.ChildId == childId, cancellationToken);
        if (incident is null)
        {
            return NotFound;
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById(link.Child.Centre.TimeZoneId);
        if (incident.SignedAtUtc is { } signed)
        {
            return AlreadySigned(incident.SignedByName, signed, zone);
        }
        var name = typedName?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            return Words.Of("Type your full name to sign.");
        }
        if (name.Length > Incident.MaxNameLength)
        {
            return Words.Of("The name is longer than {0} characters.", Incident.MaxNameLength);
        }
        if (!haveRead)
        {
            return Words.Of("Tick the box to say you have read the report.");
        }

        var now = time.GetUtcNow();
        incident.SignedAtUtc = now;
        incident.SignedByName = name;
        incident.SignedByContactId = link.ContactId;
        incident.SignedByUserId = AlagaClaims.UserIdOf(currentUser.User);
        var child = link.Child;
        db.IncidentPdfs.Add(new IncidentPdf
        {
            Id = Guid.NewGuid(),
            OrganisationId = incident.OrganisationId,
            IncidentId = incident.Id,
            CreatedAtUtc = now,
            Content = IncidentPdfMaker.Make(new IncidentPdfContent(
                incident.Id, child.Centre.Name, $"{child.FirstName} {child.LastName}", child.DateOfBirth, zone,
                incident.OccurredAtUtc, incident.Location, incident.WhatHappened, incident.Injury, incident.FirstAid, incident.WhoWasTold,
                incident.RecordedByName, incident.RecordedAtUtc, incident.CorrectedByName, incident.CorrectedAtUtc,
                name, link.Relationship, currentUser.User.Identity?.Name, now)),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception e) when (SqlErrorOf(e) is 2601 or 2627 or 51000 or 1205)
        {
            // Another guardian signed it at the same moment: theirs stands. 2601 and 2627 are the
            // second PDF for the report; 51000 is the trigger keeping a signed report as it is;
            // 1205 is SQL Server choosing this save as a deadlock's victim and rolling it back.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            var other = await again.Incidents.AsNoTracking().SingleAsync(i => i.Id == incidentId, cancellationToken);
            return other.SignedAtUtc is { } otherSigned
                ? AlreadySigned(other.SignedByName, otherSigned, zone)
                : Words.Of("Your signature wasn't saved because the report was busy. Please sign again.");
        }
        changes?.Publish(incident.CentreId);
        return null;
    }

    /// <summary>The signed PDF for the centre's staff who see children at the report's centre; null otherwise, or before it is signed.</summary>
    public async Task<IncidentPdfFile?> PdfAsync(Guid incidentId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var incident = await db.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == incidentId, cancellationToken);
        return incident is null || !ChildrenAccess.CanSee(currentUser.User, incident.CentreId)
            ? null
            : await PdfOfAsync(db, incident, cancellationToken);
    }

    /// <summary>The signed PDF for the child's guardian; null when the child isn't theirs, or before it is signed.</summary>
    public async Task<IncidentPdfFile?> FamilyPdfAsync(Guid childId, Guid incidentId, CancellationToken cancellationToken = default)
    {
        if (family is null || await family.MyLinkAsync(childId, cancellationToken) is null)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var incident = await db.Incidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == incidentId && i.ChildId == childId, cancellationToken);
        return incident is null ? null : await PdfOfAsync(db, incident, cancellationToken);
    }

    private static async Task<IncidentPdfFile?> PdfOfAsync(AlagaDbContext db, Incident incident, CancellationToken cancellationToken)
    {
        var content = await db.IncidentPdfs.AsNoTracking()
            .Where(p => p.IncidentId == incident.Id)
            .Select(p => p.Content)
            .SingleOrDefaultAsync(cancellationToken);
        if (content is null)
        {
            return null;
        }
        var child = await db.Children.AsNoTracking().Where(c => c.Id == incident.ChildId).Select(c => c.FirstName + "-" + c.LastName).SingleAsync(cancellationToken);
        var safe = new string(child.Select(ch => char.IsLetterOrDigit(ch) || ch == '-' ? ch : '-').ToArray());
        return new IncidentPdfFile(content, $"incident-report-{safe}-{incident.OccurredAtUtc:yyyy-MM-dd}.pdf");
    }

    private static async Task<HashSet<Guid>> PdfIdsAsync(AlagaDbContext db, List<Guid> incidentIds, CancellationToken cancellationToken) =>
        incidentIds.Count == 0
            ? []
            : (await db.IncidentPdfs.AsNoTracking().Where(p => incidentIds.Contains(p.IncidentId)).Select(p => p.IncidentId).ToListAsync(cancellationToken)).ToHashSet();

    private static FamilyIncident ToFamily(Incident i, Child child, TimeZoneInfo zone, bool hasPdf) => new(
        i.Id, child.Id, ShortName(child), TimeZoneInfo.ConvertTime(i.OccurredAtUtc, zone), i.Location, i.WhatHappened, i.Injury, i.FirstAid,
        i.WhoWasTold, i.RecordedByName, i.SignedByName, i.SignedAtUtc is { } signed ? TimeZoneInfo.ConvertTime(signed, zone) : null, hasPdf);

    /// <summary>
    /// The SQL Server error number behind a failed save, or null. A deadlock comes wrapped once
    /// more, by the execution strategy, as a transient failure.
    /// </summary>
    private static int? SqlErrorOf(Exception e) => e switch
    {
        DbUpdateException { InnerException: SqlException sql } => sql.Number,
        InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException sql } } => sql.Number,
        _ => null,
    };

    private static string AlreadySigned(string? name, DateTimeOffset signedAtUtc, TimeZoneInfo zone) =>
        Words.Of("This report is already signed, by {0} on {1}.", name, Dates.Format(TimeZoneInfo.ConvertTime(signedAtUtc, zone), "MMMM d 'at' h:mm tt"));

    private static string ShortName(Child child) => string.IsNullOrWhiteSpace(child.PreferredName) ? child.FirstName : child.PreferredName;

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
                i.RecordedByName, i.RecordedAtUtc, i.CorrectedByName, i.CorrectedAtUtc,
                i.FamilyEmailCount, i.SignedByName, i.SignedAtUtc, db.IncidentPdfs.Any(p => p.IncidentId == i.Id)))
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
        if (incident.SignedAtUtc is not null)
        {
            return SignedAlready;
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

/// <summary>
/// One incident report on the child's record: who logged and corrected it, how many guardians it
/// was emailed to (null until tried), and who in the family signed it and when.
/// </summary>
public sealed record IncidentView(
    Guid Id, DateTimeOffset OccurredAtUtc, string Location, string WhatHappened, string? Injury, string? FirstAid,
    string? WhoWasTold, string RecordedByName, DateTimeOffset RecordedAtUtc, string? CorrectedByName, DateTimeOffset? CorrectedAtUtc,
    int? FamilyEmailCount = null, string? SignedByName = null, DateTimeOffset? SignedAtUtc = null, bool HasPdf = false);

/// <summary>One incident report as a child's guardian sees it, with times in the centre's time zone.</summary>
public sealed record FamilyIncident(
    Guid Id, Guid ChildId, string ChildName, DateTimeOffset OccurredAt, string Location, string WhatHappened, string? Injury, string? FirstAid,
    string? WhoWasTold, string RecordedByName, string? SignedByName, DateTimeOffset? SignedAt, bool HasPdf);

/// <summary>A signed report's PDF and the name to download it as.</summary>
public sealed record IncidentPdfFile(byte[] Content, string FileName);

/// <summary>A director's correction of an incident report; <paramref name="OccurredAtLocal"/> is in the centre's time zone.</summary>
public sealed record IncidentCorrection(
    DateTime OccurredAtLocal, string? Location, string? WhatHappened, string? Injury, string? FirstAid, string? WhoWasTold);
