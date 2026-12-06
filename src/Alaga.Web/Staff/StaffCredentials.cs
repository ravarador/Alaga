using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Staff;

/// <summary>One of a staff member's credentials, as recorded.</summary>
public sealed record CredentialRow(
    Guid Id, StaffCredentialKind Kind, DateOnly IssuedOn, DateOnly? ExpiresOn, string? Reference, string? Note,
    DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>Whether a credential needs the director's attention.</summary>
public enum CredentialAlert
{
    /// <summary>Nothing to do now.</summary>
    None,

    /// <summary>Expires or is due within <see cref="CredentialRules.DueSoonDays"/> days.</summary>
    DueSoon,

    /// <summary>Past its expiry or due day.</summary>
    Overdue,

    /// <summary>Needed, and none is on file.</summary>
    Missing,
}

/// <summary>Where one kind of credential stands for a staff member: needed or not, the alert, the day it is due, and how it reads.</summary>
public sealed record CredentialState(
    StaffCredentialKind Kind, bool Needed, CredentialAlert Alert, DateOnly? DueOn, string Text, CredentialRow? Latest)
{
    /// <summary>The short flag for lists, or null when there is nothing to flag.</summary>
    public string? Flag => Alert switch
    {
        CredentialAlert.Missing => $"{CredentialRules.Short(Kind)}: missing",
        CredentialAlert.Overdue => $"{CredentialRules.Short(Kind)}: overdue",
        CredentialAlert.DueSoon => $"{CredentialRules.Short(Kind)}: due {CredentialRules.Day(DueOn!.Value)}",
        _ => null,
    };
}

/// <summary>A credential to record.</summary>
public sealed record CredentialInput(StaffCredentialKind? Kind, DateOnly? IssuedOn, DateOnly? ExpiresOn, string? Reference, string? Note);

/// <summary>
/// The rules for staff credentials (Milestone 3.3), from O. Reg. 137/15 (e-Laws, read Dec 6, 2026):
/// s. 58(2) has the licensee ensure the supervisor and staff counted toward the ratios hold a valid
/// standard first aid certification including infant and child CPR (s. 58(4) allows a new employee
/// up to three months); s. 60(1) asks for a vulnerable sector check from every employee before they
/// start, and from every volunteer or student on placement before they interact with children;
/// s. 62(1)(a) asks for a new check on or before every fifth anniversary of the last; s. 62(1)(b) and
/// (2) ask for an offence declaration in every other calendar year, no later than 15 days after the
/// anniversary of the last declaration or check; s. 54(1) counts a registered early childhood
/// educator as qualified while a member in good standing of the College of Early Childhood Educators.
/// </summary>
public static class CredentialRules
{
    /// <summary>
    /// How far ahead a credential shows as due soon: the build plan's checklist has the director
    /// alerted 30 days before an expiry. Alaga's choice, not a rule.
    /// </summary>
    public const int DueSoonDays = 30;

    /// <summary>The kinds, in the order the page shows them.</summary>
    public static readonly IReadOnlyList<StaffCredentialKind> Kinds =
    [
        StaffCredentialKind.EceRegistration, StaffCredentialKind.FirstAid,
        StaffCredentialKind.VulnerableSectorCheck, StaffCredentialKind.OffenceDeclaration,
    ];

    public static string Describe(StaffCredentialKind kind) => kind switch
    {
        StaffCredentialKind.EceRegistration => "College of Early Childhood Educators registration",
        StaffCredentialKind.FirstAid => "Standard first aid with infant and child CPR",
        StaffCredentialKind.VulnerableSectorCheck => "Vulnerable sector check",
        StaffCredentialKind.OffenceDeclaration => "Offence declaration",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The short name, for flags in lists.</summary>
    public static string Short(StaffCredentialKind kind) => kind switch
    {
        StaffCredentialKind.EceRegistration => "RECE registration",
        StaffCredentialKind.FirstAid => "First aid",
        StaffCredentialKind.VulnerableSectorCheck => "Vulnerable sector check",
        StaffCredentialKind.OffenceDeclaration => "Offence declaration",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>What the day on the credential is called.</summary>
    public static string IssuedLabel(StaffCredentialKind kind) => kind switch
    {
        StaffCredentialKind.EceRegistration => "Registered or renewed on",
        StaffCredentialKind.FirstAid => "Certified on",
        StaffCredentialKind.VulnerableSectorCheck => "Date of the check",
        _ => "Signed on",
    };

    /// <summary>What the expiry is called, for the kinds that have one.</summary>
    public static string ExpiresLabel(StaffCredentialKind kind) =>
        kind == StaffCredentialKind.EceRegistration ? "Renewal due" : "Expires on";

    /// <summary>A registration and a first aid certificate carry their own expiry; a check's and a declaration's due days follow from s. 62.</summary>
    public static bool HasExpiry(StaffCredentialKind kind) => kind is StaffCredentialKind.EceRegistration or StaffCredentialKind.FirstAid;

    /// <summary>s. 58(2): the supervisor and staff counted toward the ratios.</summary>
    public static bool NeedsFirstAid(StaffKind kind) => kind == StaffKind.Supervisor || StaffService.CountsTowardRatios(kind);

    /// <summary>
    /// s. 60(1): employees (the supervisor, educators, a student who is an employee, other staff such
    /// as a cook), and volunteers or students on placement. Resource consultants and duty parents
    /// are covered by other sections that weren't read: UNVERIFIED, so they aren't flagged.
    /// </summary>
    public static bool NeedsScreening(StaffKind kind) =>
        kind is StaffKind.Employee or StaffKind.Supervisor or StaffKind.StudentEmployee or StaffKind.StudentOrVolunteer or StaffKind.Other;

    /// <summary>s. 54(1): a registered early childhood educator, while a member in good standing.</summary>
    public static bool NeedsRegistration(StaffQualification qualification) => qualification == StaffQualification.RegisteredEarlyChildhoodEducator;

    /// <summary>s. 62(1)(a): a new check on or before the fifth anniversary of the last.</summary>
    public static DateOnly NextCheckDue(DateOnly lastCheck) => lastCheck.AddYears(5);

    /// <summary>s. 62(1)(b) and (2): a declaration no later than 15 days after the anniversary of the last declaration or check.</summary>
    public static DateOnly NextDeclarationDue(DateOnly lastDeclarationOrCheck) => lastDeclarationOrCheck.AddYears(1).AddDays(15);

    public static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);

    /// <summary>What is wrong with a credential to record, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(CredentialInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is not { } kind || !Enum.IsDefined(kind))
        {
            problems.Add("Choose the credential.");
            return problems;
        }
        if (input.IssuedOn is not { } issued)
        {
            problems.Add($"Enter the day: {IssuedLabel(kind).ToLowerInvariant()}.");
        }
        else if (issued > today)
        {
            problems.Add("The day on the credential can't be in the future.");
        }
        if (HasExpiry(kind))
        {
            if (input.ExpiresOn is not { } expires)
            {
                problems.Add(kind == StaffCredentialKind.FirstAid
                    ? "Enter the day the certificate expires, as printed on it."
                    : "Enter the day the registration is due for renewal, as the College shows it.");
            }
            else if (input.IssuedOn is { } from && expires <= from)
            {
                problems.Add("The expiry must come after the day on the credential.");
            }
        }
        else if (input.ExpiresOn is not null)
        {
            problems.Add("A check or a declaration has no expiry to enter: Alaga works out when the next is due.");
        }
        if (input.Reference?.Trim().Length > StaffCredential.MaxReferenceLength)
        {
            problems.Add($"The number can be at most {StaffCredential.MaxReferenceLength} characters.");
        }
        if (input.Note?.Trim().Length > StaffCredential.MaxNoteLength)
        {
            problems.Add($"The note can be at most {StaffCredential.MaxNoteLength} characters.");
        }
        return problems;
    }

    /// <summary>
    /// Where each kind stands for a staff member, in <see cref="Kinds"/> order, from all their
    /// credentials, what kind of staff they are, their qualification, their first day and today.
    /// Someone who hasn't started is asked for what they need before their first day.
    /// </summary>
    public static IReadOnlyList<CredentialState> StatesOf(
        StaffKind staffKind, StaffQualification qualification, DateOnly? startDate, IReadOnlyCollection<CredentialRow> credentials, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        CredentialRow? Latest(StaffCredentialKind kind) => credentials
            .Where(c => c.Kind == kind)
            .OrderByDescending(c => c.IssuedOn).ThenByDescending(c => c.RecordedAtUtc)
            .FirstOrDefault();
        var registration = Latest(StaffCredentialKind.EceRegistration);
        var firstAid = Latest(StaffCredentialKind.FirstAid);
        var check = Latest(StaffCredentialKind.VulnerableSectorCheck);
        var declaration = Latest(StaffCredentialKind.OffenceDeclaration);

        CredentialState Missing(StaffCredentialKind kind, string why)
        {
            if (startDate is { } start && start > today)
            {
                return new(kind, true, start.DayNumber - today.DayNumber <= DueSoonDays ? CredentialAlert.DueSoon : CredentialAlert.None, start,
                    $"None on file yet: needed before the first day, {Day(start)}. {why}", null);
            }
            return new(kind, true, CredentialAlert.Missing, null, $"None on file. {why}", null);
        }

        CredentialState Dated(StaffCredentialKind kind, CredentialRow latest, DateOnly due, string overdue, string soon, string fine) =>
            due < today ? new(kind, true, CredentialAlert.Overdue, due, overdue, latest)
            : due.DayNumber - today.DayNumber <= DueSoonDays ? new(kind, true, CredentialAlert.DueSoon, due, soon, latest)
            : new(kind, true, CredentialAlert.None, due, fine, latest);

        var states = new List<CredentialState>();

        // s. 54(1): a registered early childhood educator, while a member in good standing.
        if (registration is { ExpiresOn: { } renewal })
        {
            states.Add(NeedsRegistration(qualification)
                ? Dated(StaffCredentialKind.EceRegistration, registration, renewal,
                    $"Renewal was due {Day(renewal)}: check the College's public register before counting them as qualified.",
                    $"Renewal due {Day(renewal)}.", $"Registered; renewal due {Day(renewal)}.")
                : new(StaffCredentialKind.EceRegistration, false, CredentialAlert.None, renewal,
                    $"On file, renewal due {Day(renewal)}; not needed, as they aren't recorded as a registered early childhood educator.", registration));
        }
        else
        {
            states.Add(NeedsRegistration(qualification)
                ? Missing(StaffCredentialKind.EceRegistration, "Recorded as a registered early childhood educator: a member in good standing of the College (O. Reg. 137/15, s. 54(1)).")
                : new(StaffCredentialKind.EceRegistration, false, CredentialAlert.None, null, "Not needed: not recorded as a registered early childhood educator.", null));
        }

        // s. 58(2): first aid with infant and child CPR.
        if (firstAid is { ExpiresOn: { } expires })
        {
            states.Add(NeedsFirstAid(staffKind)
                ? Dated(StaffCredentialKind.FirstAid, firstAid, expires,
                    $"Expired {Day(expires)}: O. Reg. 137/15, s. 58(2) asks for a valid certification.",
                    $"Expires {Day(expires)}.", $"Valid until {Day(expires)}.")
                : new(StaffCredentialKind.FirstAid, false, CredentialAlert.None, expires, $"Valid until {Day(expires)}; not needed for their kind of staff.", firstAid));
        }
        else
        {
            states.Add(NeedsFirstAid(staffKind)
                ? Missing(StaffCredentialKind.FirstAid, "O. Reg. 137/15, s. 58(2) asks the supervisor and staff counted toward the ratios for it; s. 58(4) allows a new employee up to three months.")
                : new(StaffCredentialKind.FirstAid, false, CredentialAlert.None, null, "Not needed for their kind of staff (s. 58(2)).", null));
        }

        // s. 60(1) and s. 62: a check, then a declaration in each year between checks.
        if (!NeedsScreening(staffKind))
        {
            states.Add(new(StaffCredentialKind.VulnerableSectorCheck, false, CredentialAlert.None, check is null ? null : NextCheckDue(check.IssuedOn),
                check is null ? "Not flagged for their kind of staff." : $"Dated {Day(check.IssuedOn)}; not flagged for their kind of staff.", check));
            states.Add(new(StaffCredentialKind.OffenceDeclaration, false, CredentialAlert.None, null,
                declaration is null ? "Not flagged for their kind of staff." : $"Signed {Day(declaration.IssuedOn)}; not flagged for their kind of staff.", declaration));
            return states;
        }
        if (check is null)
        {
            states.Add(Missing(StaffCredentialKind.VulnerableSectorCheck, "O. Reg. 137/15, s. 60(1) asks for one before they start."));
            states.Add(new(StaffCredentialKind.OffenceDeclaration, false, CredentialAlert.None, null,
                "Due each year after the vulnerable sector check, once there is one.", declaration));
            return states;
        }
        var checkDue = NextCheckDue(check.IssuedOn);
        states.Add(Dated(StaffCredentialKind.VulnerableSectorCheck, check, checkDue,
            $"A new check was due by {Day(checkDue)} (O. Reg. 137/15, s. 62(1)(a)).",
            $"A new check is due by {Day(checkDue)}.", $"Dated {Day(check.IssuedOn)}; a new check is due by {Day(checkDue)}."));

        // A declaration before the check doesn't count: the check starts the count again.
        var current = declaration is not null && declaration.IssuedOn >= check.IssuedOn ? declaration : null;
        var last = current?.IssuedOn ?? check.IssuedOn;
        var declarationDue = NextDeclarationDue(last);
        if (declarationDue >= checkDue)
        {
            states.Add(new(StaffCredentialKind.OffenceDeclaration, false, CredentialAlert.None, null,
                $"Not needed before the new check, due by {Day(checkDue)}: none is needed in a year with a check (s. 62(1)(b)).", current));
        }
        else
        {
            states.Add(Dated(StaffCredentialKind.OffenceDeclaration, current ?? check, declarationDue,
                $"A declaration was due by {Day(declarationDue)} (O. Reg. 137/15, s. 62(2)).",
                $"A declaration is due by {Day(declarationDue)}.",
                $"{(current is null ? "Check" : "Last declaration")} {Day(last)}; the next declaration is due by {Day(declarationDue)}.") with { Latest = current });
        }
        return states;
    }
}

/// <summary>A current staff member with a credential missing, overdue or due within <see cref="CredentialRules.DueSoonDays"/> days (Milestone 3.3, task 2).</summary>
public sealed record StaffCredentialAlert(Guid StaffId, string FullName, Guid CentreId, string CentreName, IReadOnlyList<CredentialState> Flagged)
{
    /// <summary>Whether anything is already missing or overdue, rather than only due soon.</summary>
    public bool IsUrgent => Flagged.Any(s => s.Alert is CredentialAlert.Missing or CredentialAlert.Overdue);
}

/// <summary>A staff member's page: who they are, where each credential stands, and every credential recorded, newest first.</summary>
public sealed record StaffMemberCredentials(
    Guid StaffId, string FullName, string CentreName, StaffKind Kind, StaffQualification Qualification, DateOnly? StartDate,
    bool IsCurrent, DateOnly Today, IReadOnlyList<CredentialState> States, IReadOnlyList<CredentialRow> History);

/// <summary>
/// Staff credentials (Milestone 3.3, task 1): the centre's managers (owners, regional managers and
/// directors, as for staff records, <see cref="StaffAccess"/>) record and see them; educators don't,
/// and nor does anyone outside the organisation. Rows go through the tenant-scoped context, so they
/// stay in the organisation and land in the audit log.
/// </summary>
public sealed class StaffCredentialService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string NotFound = "That staff member wasn't found.";

    /// <summary>A staff member's credentials, or null when they aren't the person's to see.</summary>
    public async Task<StaffMemberCredentials?> ForAsync(Guid staffId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var member = await MemberAsync(db, staffId, cancellationToken);
        if (member is null)
        {
            return null;
        }
        var history = (await AllAsync(db, [staffId], cancellationToken)).GetValueOrDefault(staffId) ?? [];
        var today = TodayAt(member.TimeZoneId);
        return new StaffMemberCredentials(
            member.Id, member.FullName, member.CentreName, member.Kind, member.Qualification, member.StartDate,
            member.EndDate is null || member.EndDate >= today, today,
            CredentialRules.StatesOf(member.Kind, member.Qualification, member.StartDate, history, today),
            history);
    }

    /// <summary>
    /// The current staff members, at the centres the person manages, with a credential that needs
    /// attention: by centre, the urgent ones (missing or overdue) first, then by name. Empty for
    /// anyone who doesn't manage staff.
    /// </summary>
    public async Task<IReadOnlyList<StaffCredentialAlert>> AlertsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().Select(c => new { c.Id, c.Name, c.TimeZoneId }).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .ToList();
        if (centres.Count == 0)
        {
            return [];
        }
        var ids = centres.Select(c => c.Id).ToList();
        var staff = await db.Staff.AsNoTracking()
            .Where(s => ids.Contains(s.CentreId))
            .Select(s => new { s.Id, s.CentreId, s.FullName, s.Kind, s.Qualification, s.StartDate, s.EndDate })
            .ToListAsync(cancellationToken);
        var credentials = await AllAsync(db, staff.Select(s => s.Id).ToList(), cancellationToken);
        var alerts = new List<StaffCredentialAlert>();
        foreach (var centre in centres)
        {
            var today = TodayAt(centre.TimeZoneId);
            foreach (var member in staff.Where(s => s.CentreId == centre.Id && (s.EndDate is null || s.EndDate >= today)))
            {
                var flagged = CredentialRules.StatesOf(member.Kind, member.Qualification, member.StartDate, credentials.GetValueOrDefault(member.Id) ?? [], today)
                    .Where(s => s.Alert != CredentialAlert.None)
                    .ToList();
                if (flagged.Count > 0)
                {
                    alerts.Add(new StaffCredentialAlert(member.Id, member.FullName, centre.Id, centre.Name, flagged));
                }
            }
        }
        return alerts
            .OrderBy(a => a.CentreName, StringComparer.CurrentCultureIgnoreCase)
            .ThenByDescending(a => a.IsUrgent)
            .ThenBy(a => a.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>Records a credential. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordAsync(Guid staffId, CredentialInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var member = await MemberAsync(db, staffId, cancellationToken);
        if (member is null)
        {
            return [NotFound];
        }
        var problems = CredentialRules.Check(input, TodayAt(member.TimeZoneId));
        if (problems.Count > 0)
        {
            return problems;
        }
        db.StaffCredentials.Add(new StaffCredential
        {
            Id = Guid.NewGuid(),
            OrganisationId = member.OrganisationId,
            StaffMemberId = member.Id,
            Kind = input.Kind!.Value,
            IssuedOn = input.IssuedOn!.Value,
            ExpiresOn = input.ExpiresOn,
            Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim(),
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Every credential of the staff members given, newest first, by staff member.</summary>
    internal static async Task<Dictionary<Guid, List<CredentialRow>>> AllAsync(AlagaDbContext db, IReadOnlyCollection<Guid> staffIds, CancellationToken cancellationToken)
    {
        var rows = await db.StaffCredentials.AsNoTracking()
            .Where(c => staffIds.Contains(c.StaffMemberId))
            .OrderByDescending(c => c.RecordedAtUtc).ThenByDescending(c => c.IssuedOn)
            .Select(c => new { c.StaffMemberId, Row = new CredentialRow(c.Id, c.Kind, c.IssuedOn, c.ExpiresOn, c.Reference, c.Note, c.RecordedAtUtc, c.RecordedByName) })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.StaffMemberId).ToDictionary(g => g.Key, g => g.Select(r => r.Row).ToList());
    }

    private sealed record MemberRow(
        Guid Id, Guid OrganisationId, Guid CentreId, string FullName, string CentreName, string TimeZoneId,
        StaffKind Kind, StaffQualification Qualification, DateOnly? StartDate, DateOnly? EndDate);

    private async Task<MemberRow?> MemberAsync(AlagaDbContext db, Guid staffId, CancellationToken cancellationToken)
    {
        var member = await db.Staff.AsNoTracking()
            .Where(s => s.Id == staffId)
            .Select(s => new MemberRow(s.Id, s.OrganisationId, s.CentreId, s.FullName, s.Centre.Name, s.Centre.TimeZoneId,
                s.Kind, s.Qualification, s.StartDate, s.EndDate))
            .SingleOrDefaultAsync(cancellationToken);
        return member is not null && StaffAccess.CanManage(currentUser.User, member.CentreId) ? member : null;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).DateTime);

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A manager" : name.Trim();
        return name.Length <= StaffCredential.MaxNameLength ? name : name[..StaffCredential.MaxNameLength];
    }
}
