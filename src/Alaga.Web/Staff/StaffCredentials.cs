using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;
using Alaga.Ratios;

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
    /// <summary>The province whose rules these are, which names the credential.</summary>
    public string Province { get; init; } = Provinces.Ontario;

    /// <summary>The short flag for lists, or null when there is nothing to flag.</summary>
    public string? Flag => Alert switch
    {
        CredentialAlert.Missing => Words.Of("{0}: missing", CredentialRules.Short(Kind, Province)),
        CredentialAlert.Overdue => Words.Of("{0}: overdue", CredentialRules.Short(Kind, Province)),
        CredentialAlert.DueSoon => Words.Of("{0}: due {1}", CredentialRules.Short(Kind, Province), CredentialRules.Day(DueOn!.Value)),
        _ => null,
    };
}

/// <summary>What the rules about credentials need to know of a staff member and their centre.</summary>
/// <param name="QualificationReference">The number on their certificate or registration, on the staff record.</param>
/// <param name="TurnsEighteenOn">The day a younger person turns 18, or null for an adult.</param>
/// <param name="SupervisorNeedsLevel3">Alberta: whether the centre runs day care or out-of-school care, whose supervisor is certified at Level 3.</param>
/// <param name="ShortOfFirstAid">Alberta: whether fewer than one in two of the centre's educators have valid first aid.</param>
public sealed record StaffFacts(
    string Province, StaffKind Kind, StaffQualification Qualification, DateOnly? StartDate = null,
    string? QualificationReference = null, DateOnly? TurnsEighteenOn = null, bool SupervisorNeedsLevel3 = true, bool ShortOfFirstAid = false)
{
    public bool IsAdult(DateOnly day) => TurnsEighteenOn is null || TurnsEighteenOn <= day;
}

/// <summary>A credential to record.</summary>
public sealed record CredentialInput(StaffCredentialKind? Kind, DateOnly? IssuedOn, DateOnly? ExpiresOn, string? Reference, string? Note);

/// <summary>
/// The rules for staff credentials (Milestone 3.3). Alberta's are in <see cref="AlbertaStaffRules"/>.
/// Ontario's are here, from O. Reg. 137/15 (e-Laws, read Dec 6, 2026):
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

    private static readonly IReadOnlyList<StaffCredentialKind> OntarioKinds =
    [
        StaffCredentialKind.EceRegistration, StaffCredentialKind.FirstAid,
        StaffCredentialKind.VulnerableSectorCheck, StaffCredentialKind.OffenceDeclaration,
    ];

    /// <summary>The kinds a centre in the province keeps, in the order the page shows them.</summary>
    public static IReadOnlyList<StaffCredentialKind> KindsIn(string province) => province switch
    {
        Provinces.Ontario => OntarioKinds,
        Provinces.Alberta => AlbertaStaffRules.Kinds,
        _ => [StaffCredentialKind.FirstAid, StaffCredentialKind.VulnerableSectorCheck],
    };

    public static string Describe(StaffCredentialKind kind, string province) => kind switch
    {
        StaffCredentialKind.EceRegistration => Words.Of("College of Early Childhood Educators registration"),
        StaffCredentialKind.FirstAid when province == Provinces.Ontario => Words.Of("Standard first aid with infant and child CPR"),
        StaffCredentialKind.FirstAid => Words.Of("First aid certificate"),
        StaffCredentialKind.VulnerableSectorCheck when province == Provinces.Alberta => Words.Of("Criminal record check with a vulnerable sector search"),
        StaffCredentialKind.VulnerableSectorCheck => Words.Of("Vulnerable sector check"),
        StaffCredentialKind.OffenceDeclaration => Words.Of("Offence declaration"),
        StaffCredentialKind.EceCertificate => Words.Of("Early childhood educator certificate"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>The short name, for flags in lists.</summary>
    public static string Short(StaffCredentialKind kind, string province) => kind switch
    {
        StaffCredentialKind.EceRegistration => Words.Of("RECE registration"),
        StaffCredentialKind.FirstAid => Words.Of("First aid"),
        StaffCredentialKind.VulnerableSectorCheck when province == Provinces.Alberta => Words.Of("Record check"),
        StaffCredentialKind.VulnerableSectorCheck => Words.Of("Vulnerable sector check"),
        StaffCredentialKind.OffenceDeclaration => Words.Of("Offence declaration"),
        StaffCredentialKind.EceCertificate => Words.Of("Certificate"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>What the day on the credential is called.</summary>
    public static string IssuedLabel(StaffCredentialKind kind) => kind switch
    {
        StaffCredentialKind.EceRegistration => Words.Of("Registered or renewed on"),
        StaffCredentialKind.FirstAid or StaffCredentialKind.EceCertificate => Words.Of("Certified on"),
        StaffCredentialKind.VulnerableSectorCheck => Words.Of("Date of the check"),
        _ => Words.Of("Signed on"),
    };

    /// <summary>What the expiry is called, for the kinds that have one.</summary>
    public static string ExpiresLabel(StaffCredentialKind kind) =>
        kind == StaffCredentialKind.EceRegistration ? Words.Of("Renewal due") : Words.Of("Expires on");

    /// <summary>
    /// A registration and a certificate carry their own expiry; a check's and a declaration's due days
    /// follow from the rules (in Ontario, s. 62).
    /// </summary>
    public static bool HasExpiry(StaffCredentialKind kind) =>
        kind is StaffCredentialKind.EceRegistration or StaffCredentialKind.FirstAid || ExpiryIsOptional(kind);

    /// <summary>
    /// An Alberta educator's certificate has no expiry today; the province can give one from March 1,
    /// 2027 (https://www.alberta.ca/strengthening-accountability-in-education-and-childcare-systems,
    /// read Dec 22, 2026).
    /// </summary>
    public static bool ExpiryIsOptional(StaffCredentialKind kind) => kind == StaffCredentialKind.EceCertificate;

    /// <summary>
    /// When the next check or declaration will be due once one of this day is recorded, with the rule;
    /// null for a kind with its own expiry.
    /// </summary>
    public static string? NextDueText(StaffCredentialKind kind, DateOnly issuedOn, DateOnly? firstDay, string province) => (kind, province) switch
    {
        (StaffCredentialKind.VulnerableSectorCheck, Provinces.Ontario) =>
            Words.Of("A new check will be due by {0}, and a declaration each year before then (O. Reg. 137/15, s. 62).", Day(NextCheckDue(issuedOn))),
        (StaffCredentialKind.OffenceDeclaration, Provinces.Ontario) =>
            Words.Of("The next declaration will be due by {0} (O. Reg. 137/15, s. 62(2)).", Day(NextDeclarationDue(issuedOn))),
        (StaffCredentialKind.VulnerableSectorCheck, Provinces.Alberta) => AlbertaStaffRules.WasTooOld(issuedOn, firstDay)
            ? Words.Of("A check has to be dated no more than six months before the first day (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).")
            : Words.Of("A new check will be due by {0} (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).", Day(AlbertaStaffRules.NextRecordCheckDue(firstDay, issuedOn))),
        _ => null,
    };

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

    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");

    /// <summary>What is wrong with a credential to record, in the form's order, or nothing.</summary>
    /// <param name="province">The province of the staff member's centre.</param>
    public static IReadOnlyList<string> Check(CredentialInput input, DateOnly today, string province)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is not { } kind || !KindsIn(province).Contains(kind))
        {
            problems.Add(Words.Of("Choose the credential."));
            return problems;
        }
        if (input.IssuedOn is not { } issued)
        {
            problems.Add(Words.Of("Enter the day: {0}.", IssuedLabel(kind).ToLowerInvariant()));
        }
        else if (issued > today)
        {
            problems.Add(Words.Of("The day on the credential can't be in the future."));
        }
        if (HasExpiry(kind))
        {
            if (input.ExpiresOn is not { } expires)
            {
                if (!ExpiryIsOptional(kind))
                {
                    problems.Add(kind == StaffCredentialKind.FirstAid
                        ? Words.Of("Enter the day the certificate expires, as printed on it.")
                        : Words.Of("Enter the day the registration is due for renewal, as the College shows it."));
                }
            }
            else if (input.IssuedOn is { } from && expires <= from)
            {
                problems.Add(Words.Of("The expiry must come after the day on the credential."));
            }
        }
        else if (input.ExpiresOn is not null)
        {
            problems.Add(Words.Of("A check or a declaration has no expiry to enter: Alaga works out when the next is due."));
        }
        if (input.Reference?.Trim().Length > StaffCredential.MaxReferenceLength)
        {
            problems.Add(Words.Of("The number can be at most {0} characters.", StaffCredential.MaxReferenceLength));
        }
        if (input.Note?.Trim().Length > StaffCredential.MaxNoteLength)
        {
            problems.Add(Words.Of("The note can be at most {0} characters.", StaffCredential.MaxNoteLength));
        }
        return problems;
    }

    /// <summary>The credential of a kind that stands: the one with the latest day on it.</summary>
    public static CredentialRow? Latest(IEnumerable<CredentialRow> credentials, StaffCredentialKind kind) => credentials
        .Where(c => c.Kind == kind)
        .OrderByDescending(c => c.IssuedOn).ThenByDescending(c => c.RecordedAtUtc)
        .FirstOrDefault();

    /// <summary>Due soon within <see cref="DueSoonDays"/> days of a day still to come, nothing before that.</summary>
    internal static CredentialAlert SoonOrNone(DateOnly due, DateOnly today) =>
        due.DayNumber - today.DayNumber <= DueSoonDays ? CredentialAlert.DueSoon : CredentialAlert.None;

    /// <summary>A credential with a day it runs out or is due again: past it, close to it, or fine.</summary>
    internal static CredentialState Dated(
        StaffCredentialKind kind, CredentialRow latest, DateOnly due, DateOnly today, string overdue, string soon, string fine) =>
        due < today ? new(kind, true, CredentialAlert.Overdue, due, overdue, latest)
        : SoonOrNone(due, today) == CredentialAlert.DueSoon ? new(kind, true, CredentialAlert.DueSoon, due, soon, latest)
        : new(kind, true, CredentialAlert.None, due, fine, latest);

    /// <summary>
    /// Where each kind stands for a staff member, in the order of <see cref="KindsIn"/>, by their
    /// centre's province. For a province whose rules Alaga doesn't know, nothing is asked for.
    /// </summary>
    public static IReadOnlyList<CredentialState> StatesOf(StaffFacts facts, IReadOnlyCollection<CredentialRow> credentials, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(credentials);
        return facts.Province switch
        {
            Provinces.Ontario => OntarioStatesOf(facts.Kind, facts.Qualification, facts.StartDate, credentials, today),
            Provinces.Alberta => AlbertaStaffRules.StatesOf(facts, credentials, today),
            _ => [],
        };
    }

    /// <summary>
    /// Ontario's, from all their credentials, what kind of staff they are, their qualification,
    /// their first day and today. Someone who hasn't started is asked for what they need before
    /// their first day.
    /// </summary>
    private static List<CredentialState> OntarioStatesOf(
        StaffKind staffKind, StaffQualification qualification, DateOnly? startDate, IReadOnlyCollection<CredentialRow> credentials, DateOnly today)
    {
        var registration = Latest(credentials, StaffCredentialKind.EceRegistration);
        var firstAid = Latest(credentials, StaffCredentialKind.FirstAid);
        var check = Latest(credentials, StaffCredentialKind.VulnerableSectorCheck);
        var declaration = Latest(credentials, StaffCredentialKind.OffenceDeclaration);

        CredentialState Missing(StaffCredentialKind kind, string why)
        {
            if (startDate is { } start && start > today)
            {
                return new(kind, true, start.DayNumber - today.DayNumber <= DueSoonDays ? CredentialAlert.DueSoon : CredentialAlert.None, start,
                    Words.Of("None on file yet: needed before the first day, {0}. {1}", Day(start), why), null);
            }
            return new(kind, true, CredentialAlert.Missing, null, Words.Of("None on file. {0}", why), null);
        }

        var states = new List<CredentialState>();

        // s. 54(1): a registered early childhood educator, while a member in good standing.
        if (registration is { ExpiresOn: { } renewal })
        {
            states.Add(NeedsRegistration(qualification)
                ? Dated(StaffCredentialKind.EceRegistration, registration, renewal, today,
                    Words.Of("Renewal was due {0}: check the College's public register before counting them as qualified.", Day(renewal)),
                    Words.Of("Renewal due {0}.", Day(renewal)), Words.Of("Registered; renewal due {0}.", Day(renewal)))
                : new(StaffCredentialKind.EceRegistration, false, CredentialAlert.None, renewal,
                    Words.Of("On file, renewal due {0}; not needed, as they aren't recorded as a registered early childhood educator.", Day(renewal)), registration));
        }
        else
        {
            states.Add(NeedsRegistration(qualification)
                ? Missing(StaffCredentialKind.EceRegistration, Words.Of("Recorded as a registered early childhood educator: a member in good standing of the College (O. Reg. 137/15, s. 54(1))."))
                : new(StaffCredentialKind.EceRegistration, false, CredentialAlert.None, null, Words.Of("Not needed: not recorded as a registered early childhood educator."), null));
        }

        // s. 58(2): first aid with infant and child CPR.
        if (firstAid is { ExpiresOn: { } expires })
        {
            states.Add(NeedsFirstAid(staffKind)
                ? Dated(StaffCredentialKind.FirstAid, firstAid, expires, today,
                    Words.Of("Expired {0}: O. Reg. 137/15, s. 58(2) asks for a valid certification.", Day(expires)),
                    Words.Of("Expires {0}.", Day(expires)), Words.Of("Valid until {0}.", Day(expires)))
                : new(StaffCredentialKind.FirstAid, false, CredentialAlert.None, expires, Words.Of("Valid until {0}; not needed for their kind of staff.", Day(expires)), firstAid));
        }
        else
        {
            states.Add(NeedsFirstAid(staffKind)
                ? Missing(StaffCredentialKind.FirstAid, Words.Of("O. Reg. 137/15, s. 58(2) asks the supervisor and staff counted toward the ratios for it; s. 58(4) allows a new employee up to three months."))
                : new(StaffCredentialKind.FirstAid, false, CredentialAlert.None, null, Words.Of("Not needed for their kind of staff (s. 58(2))."), null));
        }

        // s. 60(1) and s. 62: a check, then a declaration in each year between checks.
        if (!NeedsScreening(staffKind))
        {
            states.Add(new(StaffCredentialKind.VulnerableSectorCheck, false, CredentialAlert.None, check is null ? null : NextCheckDue(check.IssuedOn),
                check is null ? Words.Of("Not flagged for their kind of staff.") : Words.Of("Dated {0}; not flagged for their kind of staff.", Day(check.IssuedOn)), check));
            states.Add(new(StaffCredentialKind.OffenceDeclaration, false, CredentialAlert.None, null,
                declaration is null ? Words.Of("Not flagged for their kind of staff.") : Words.Of("Signed {0}; not flagged for their kind of staff.", Day(declaration.IssuedOn)), declaration));
            return states;
        }
        if (check is null)
        {
            states.Add(Missing(StaffCredentialKind.VulnerableSectorCheck, Words.Of("O. Reg. 137/15, s. 60(1) asks for one before they start.")));
            states.Add(new(StaffCredentialKind.OffenceDeclaration, false, CredentialAlert.None, null,
                Words.Of("Due each year after the vulnerable sector check, once there is one."), declaration));
            return states;
        }
        var checkDue = NextCheckDue(check.IssuedOn);
        states.Add(Dated(StaffCredentialKind.VulnerableSectorCheck, check, checkDue, today,
            Words.Of("A new check was due by {0} (O. Reg. 137/15, s. 62(1)(a)).", Day(checkDue)),
            Words.Of("A new check is due by {0}.", Day(checkDue)), Words.Of("Dated {0}; a new check is due by {1}.", Day(check.IssuedOn), Day(checkDue))));

        // A declaration before the check doesn't count: the check starts the count again.
        var current = declaration is not null && declaration.IssuedOn >= check.IssuedOn ? declaration : null;
        var last = current?.IssuedOn ?? check.IssuedOn;
        var declarationDue = NextDeclarationDue(last);
        if (declarationDue >= checkDue)
        {
            states.Add(new(StaffCredentialKind.OffenceDeclaration, false, CredentialAlert.None, null,
                Words.Of("Not needed before the new check, due by {0}: none is needed in a year with a check (s. 62(1)(b)).", Day(checkDue)), current));
        }
        else
        {
            states.Add(Dated(StaffCredentialKind.OffenceDeclaration, current ?? check, declarationDue, today,
                Words.Of("A declaration was due by {0} (O. Reg. 137/15, s. 62(2)).", Day(declarationDue)),
                Words.Of("A declaration is due by {0}.", Day(declarationDue)),
                current is null
                    ? Words.Of("Check {0}; the next declaration is due by {1}.", Day(last), Day(declarationDue))
                    : Words.Of("Last declaration {0}; the next declaration is due by {1}.", Day(last), Day(declarationDue))) with { Latest = current });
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

/// <summary>
/// A staff member's page: who they are, where each credential stands, and every credential recorded,
/// newest first. The centre's province decides which kinds there are.
/// </summary>
public sealed record StaffMemberCredentials(
    Guid StaffId, string FullName, string CentreName, string Province, string TimeZoneId, StaffKind Kind, StaffQualification Qualification, DateOnly? StartDate,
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
        var today = TodayAt(member.TimeZoneId);
        var team = await TeamAsync(db, member.CentreId, member.Province, today, cancellationToken);
        var history = (await AllAsync(db, [staffId], cancellationToken)).GetValueOrDefault(staffId) ?? [];
        return new StaffMemberCredentials(
            member.Id, member.FullName, member.CentreName, member.Province, member.TimeZoneId, member.Kind, member.Qualification, member.StartDate,
            member.EndDate is null || member.EndDate >= today, today,
            CredentialRules.StatesOf(team.FactsOf(member), history, today),
            history);
    }

    /// <summary>
    /// Where a centre's staff stand as a whole on the province's rules, for the centres given (Alberta:
    /// first aid and a program supervisor at Level 3), by centre. A centre whose province has no such
    /// rules isn't listed.
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<StaffingLine>>> LinesAsync(
        AlagaDbContext db, IEnumerable<(Guid Id, string Province, DateOnly Today)> centres, CancellationToken cancellationToken)
    {
        var lines = new Dictionary<Guid, IReadOnlyList<StaffingLine>>();
        foreach (var centre in centres.Where(c => c.Province == Provinces.Alberta))
        {
            lines[centre.Id] = (await TeamAsync(db, centre.Id, centre.Province, centre.Today, cancellationToken)).Lines;
        }
        return lines;
    }

    /// <summary>What a centre's staff as a whole means for each of them: see <see cref="StaffFacts"/>.</summary>
    private sealed record Team(string Province, bool SupervisorNeedsLevel3, bool ShortOfFirstAid, IReadOnlyList<StaffingLine> Lines)
    {
        public StaffFacts FactsOf(MemberRow member) => new(
            Province, member.Kind, member.Qualification, member.StartDate, member.QualificationReference, member.TurnsEighteenOn,
            SupervisorNeedsLevel3, ShortOfFirstAid);
    }

    private static async Task<Team> TeamAsync(AlagaDbContext db, Guid centreId, string province, DateOnly today, CancellationToken cancellationToken)
    {
        if (province != Provinces.Alberta)
        {
            return new Team(province, SupervisorNeedsLevel3: true, ShortOfFirstAid: false, []);
        }
        var groups = await db.Rooms.AsNoTracking().Where(r => r.CentreId == centreId).Select(r => r.AgeGroup).Distinct().ToListAsync(cancellationToken);
        var programs = groups.Select(AgeGroups.ProgramOf).ToHashSet();
        // Preschool care has no such rule; a centre with no rooms yet is asked for one.
        var needsSupervisor = programs.Count == 0 || programs.Contains(CareProgram.DayCare) || programs.Contains(CareProgram.OutOfSchoolCare);
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centreId && (s.StartDate == null || s.StartDate <= today) && (s.EndDate == null || s.EndDate >= today))
            .Select(s => new { s.Id, s.Kind, s.Qualification })
            .ToListAsync(cancellationToken);
        var educators = staff.Where(s => AlbertaStaffRules.IsEducator(s.Kind)).Select(s => s.Id).ToList();
        var withFirstAid = await db.StaffCredentials.AsNoTracking()
            .Where(c => educators.Contains(c.StaffMemberId) && c.Kind == StaffCredentialKind.FirstAid && c.ExpiresOn >= today)
            .Select(c => c.StaffMemberId).Distinct().CountAsync(cancellationToken);
        var hasSupervisor = staff.Any(s => s is { Kind: StaffKind.Supervisor, Qualification: StaffQualification.EarlyChildhoodEducatorLevel3 });
        return new Team(
            province, needsSupervisor, withFirstAid < AlbertaStaffRules.FirstAidNeeded(educators.Count),
            AlbertaStaffRules.CentreLines(educators.Count, withFirstAid, needsSupervisor, hasSupervisor));
    }

    /// <summary>
    /// The current staff members, at the centres the person manages, with a credential that needs
    /// attention: by centre, the urgent ones (missing or overdue) first, then by name. Empty for
    /// anyone who doesn't manage staff.
    /// </summary>
    public async Task<IReadOnlyList<StaffCredentialAlert>> AlertsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().Select(c => new { c.Id, c.Name, c.Province, c.TimeZoneId }).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .ToList();
        if (centres.Count == 0)
        {
            return [];
        }
        var ids = centres.Select(c => c.Id).ToList();
        var staff = await Rows(db.Staff.Where(s => ids.Contains(s.CentreId))).ToListAsync(cancellationToken);
        var credentials = await AllAsync(db, staff.Select(s => s.Id).ToList(), cancellationToken);
        var alerts = new List<StaffCredentialAlert>();
        foreach (var centre in centres)
        {
            var today = TodayAt(centre.TimeZoneId);
            var team = await TeamAsync(db, centre.Id, centre.Province, today, cancellationToken);
            foreach (var member in staff.Where(s => s.CentreId == centre.Id && (s.EndDate is null || s.EndDate >= today)))
            {
                var flagged = CredentialRules.StatesOf(team.FactsOf(member), credentials.GetValueOrDefault(member.Id) ?? [], today)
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
            return [Words.Of(NotFound)];
        }
        var problems = CredentialRules.Check(input, TodayAt(member.TimeZoneId), member.Province);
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
        Guid Id, Guid OrganisationId, Guid CentreId, string FullName, string CentreName, string Province, string TimeZoneId,
        StaffKind Kind, StaffQualification Qualification, string? QualificationReference, DateOnly? TurnsEighteenOn, DateOnly? StartDate, DateOnly? EndDate);

    private static IQueryable<MemberRow> Rows(IQueryable<StaffMember> staff) => staff.AsNoTracking()
        .Select(s => new MemberRow(s.Id, s.OrganisationId, s.CentreId, s.FullName, s.Centre.Name, s.Centre.Province, s.Centre.TimeZoneId,
            s.Kind, s.Qualification, s.QualificationReference, s.TurnsEighteenOn, s.StartDate, s.EndDate));

    private async Task<MemberRow?> MemberAsync(AlagaDbContext db, Guid staffId, CancellationToken cancellationToken)
    {
        var member = await Rows(db.Staff.Where(s => s.Id == staffId)).SingleOrDefaultAsync(cancellationToken);
        return member is not null && StaffAccess.CanManage(currentUser.User, member.CentreId) ? member : null;
    }

    private DateOnly TodayAt(string timeZoneId) =>
        CentreTime.DayAt(time.GetUtcNow(), timeZoneId);

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A manager" : name.Trim();
        return name.Length <= StaffCredential.MaxNameLength ? name : name[..StaffCredential.MaxNameLength];
    }
}
