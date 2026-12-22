using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Staff;

/// <summary>A change to a staff record that is refused, with a message for the person making it.</summary>
public sealed class StaffRefusedException(string message) : Exception(message);

/// <summary>
/// Who may see and change staff records: owners, regional managers and directors, for the
/// centres their roles cover (product plan, roles table). Educators and billing admins don't.
/// </summary>
public static class StaffAccess
{
    public static readonly IReadOnlySet<Role> Managers = new HashSet<Role> { Role.Owner, Role.RegionalManager, Role.Director };

    public static bool CanManage(ClaimsPrincipal user, Guid centreId) =>
        AlagaClaims.RolesOf(user).Any(r => Managers.Contains(r.Role) && (r.CentreId is null || r.CentreId == centreId));
}

public sealed record StaffRow(
    Guid Id, Guid CentreId, string FullName, string? Phone, string? Email,
    StaffKind Kind, StaffQualification Qualification, string? QualificationReference,
    DateOnly? StartDate, DateOnly? EndDate, bool IsCurrent, bool HasPin = false,
    DateOnly? TurnsEighteenOn = null, bool StandsInForSupervisor = false);

/// <summary>A centre's staff, with its province, which decides the kinds of staff and qualifications there are.</summary>
/// <param name="Lines">Where the staff stand as a whole on the province's rules (<see cref="StaffingLine"/>).</param>
public sealed record CentreStaff(
    Guid CentreId, string CentreName, string Province, IReadOnlyList<StaffRow> Current, IReadOnlyList<StaffRow> Former, IReadOnlyList<StaffingLine> Lines)
{
    /// <summary>
    /// Current staff who hold a qualification: any in O. Reg. 137/15, s. 54, or in Alberta a
    /// certificate at any level.
    /// </summary>
    public int Qualified => Current.Count(s => s.Qualification != StaffQualification.None);
}

/// <param name="TurnsEighteenOn">For someone under 18, the day they turn 18. Kept only where the rules treat them differently (Alberta).</param>
/// <param name="StandsInForSupervisor">Whether they are designated to take the program supervisor's place while they are away (Alberta).</param>
public sealed record StaffInput(
    Guid CentreId, string? FullName, string? Phone, string? Email,
    StaffKind Kind, StaffQualification Qualification, string? QualificationReference,
    DateOnly? StartDate, DateOnly? EndDate, DateOnly? TurnsEighteenOn = null, bool StandsInForSupervisor = false);

/// <summary>
/// Reads and changes staff records (Milestone 1.1, task 4). Every change is checked against
/// <see cref="StaffAccess"/> here, not only hidden on screen, and goes through the tenant-scoped
/// context, so it stays in the organisation and lands in the audit log.
/// </summary>
public sealed class StaffService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, ChildrenService children, TimeProvider time)
{
    public async Task<IReadOnlyList<CentreStaff>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var user = currentUser.User;
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = (await db.Centres.AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken))
            .Where(c => StaffAccess.CanManage(user, c.Id))
            .ToList();
        var ids = centres.Select(c => c.Id).ToList();
        // Who is on staff today, by each centre's own date.
        var todays = centres.ToDictionary(c => c.Id, c => children.TodayAt(c.TimeZoneId));
        var staff = (await db.Staff.AsNoTracking().Where(s => ids.Contains(s.CentreId)).ToListAsync(cancellationToken))
            .OrderBy(s => s.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(s => new StaffRow(
                s.Id, s.CentreId, s.FullName, s.Phone, s.Email, s.Kind, s.Qualification, s.QualificationReference,
                s.StartDate, s.EndDate, s.IsCurrent(todays[s.CentreId]), s.PinHash != null, s.TurnsEighteenOn, s.StandsInForSupervisor))
            .ToList();
        var lines = await StaffCredentialService.LinesAsync(db, centres.Select(c => (c.Id, c.Province, todays[c.Id])), cancellationToken);

        return centres
            .Select(c => new CentreStaff(
                c.Id, c.Name, c.Province,
                staff.Where(s => s.CentreId == c.Id && s.IsCurrent).ToList(),
                staff.Where(s => s.CentreId == c.Id && !s.IsCurrent).ToList(),
                lines.GetValueOrDefault(c.Id) ?? []))
            .ToList();
    }

    public async Task<Guid> AddAsync(StaffInput input, CancellationToken cancellationToken = default)
    {
        RequireManager(input.CentreId);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.SingleOrDefaultAsync(c => c.Id == input.CentreId, cancellationToken)
            ?? throw new StaffRefusedException(Words.Of("That centre wasn't found."));
        var member = new StaffMember
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            FullName = "",
            CreatedAtUtc = time.GetUtcNow(),
        };
        Apply(member, input, centre.Province, children.TodayAt(centre.TimeZoneId));
        db.Staff.Add(member);
        await db.SaveChangesAsync(cancellationToken);
        return member.Id;
    }

    public async Task UpdateAsync(Guid staffId, StaffInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var member = await db.Staff.SingleOrDefaultAsync(s => s.Id == staffId, cancellationToken);
        if (member is null || !StaffAccess.CanManage(currentUser.User, member.CentreId))
        {
            throw new StaffRefusedException(Words.Of("That staff member wasn't found."));
        }
        if (input.CentreId != member.CentreId)
        {
            // Moving someone to another centre needs the right to change staff at both.
            RequireManager(input.CentreId);
        }
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == input.CentreId, cancellationToken)
            ?? throw new StaffRefusedException(Words.Of("That centre wasn't found."));
        member.CentreId = centre.Id;
        Apply(member, input, centre.Province, children.TodayAt(centre.TimeZoneId));
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// The kinds of staff a centre in the province has. Alberta's regulation has no co-operative duty
    /// parents or resource consultants: a parent volunteer counts in preschool care (Schedule 1,
    /// s. 27.2(2)), and a student who is an employee is an employee.
    /// </summary>
    public static IReadOnlyList<StaffKind> KindsIn(string province) => province == Provinces.Alberta
        ? [StaffKind.Employee, StaffKind.Supervisor, StaffKind.StudentOrVolunteer, StaffKind.DutyParent, StaffKind.Other]
        : Enum.GetValues<StaffKind>();

    /// <summary>
    /// The qualifications a centre in the province records: O. Reg. 137/15, s. 54's in Ontario, and
    /// Alberta's three levels of certificate (Alta. Reg. 143/2008, Schedule 1, ss. 26 and 29 to 30.2).
    /// </summary>
    public static IReadOnlyList<StaffQualification> QualificationsIn(string province) => province switch
    {
        Provinces.Ontario =>
        [
            StaffQualification.None, StaffQualification.RegisteredEarlyChildhoodEducator, StaffQualification.DirectorApproved,
            StaffQualification.ChildAndYouthCare, StaffQualification.RecreationAndLeisure, StaffQualification.OntarioCertifiedTeacher,
        ],
        Provinces.Alberta =>
        [
            StaffQualification.None, StaffQualification.EarlyChildhoodEducatorLevel1,
            StaffQualification.EarlyChildhoodEducatorLevel2, StaffQualification.EarlyChildhoodEducatorLevel3,
        ],
        _ => [StaffQualification.None],
    };

    public static string KindText(StaffKind kind, string province) => kind switch
    {
        StaffKind.Employee => Words.Of("Employee"),
        StaffKind.Supervisor when province == Provinces.Alberta => Words.Of("Program supervisor"),
        StaffKind.Supervisor => Words.Of("Supervisor"),
        StaffKind.StudentEmployee => Words.Of("Student who is an employee"),
        StaffKind.StudentOrVolunteer => Words.Of("Student or volunteer (not an employee)"),
        StaffKind.ResourceConsultant => Words.Of("Resource consultant"),
        StaffKind.DutyParent when province == Provinces.Alberta => Words.Of("Parent volunteer (preschool care)"),
        StaffKind.DutyParent => Words.Of("Duty parent (co-operative)"),
        StaffKind.Other => Words.Of("Other staff, such as a cook"),
        _ => kind.ToString(),
    };

    public static string QualificationText(StaffQualification qualification, string province) => qualification switch
    {
        StaffQualification.None when province == Provinces.Alberta => Words.Of("Not certified"),
        StaffQualification.None => Words.Of("Not qualified"),
        StaffQualification.RegisteredEarlyChildhoodEducator => Words.Of("Registered early childhood educator (RECE)"),
        StaffQualification.DirectorApproved => Words.Of("Approved by a Ministry director"),
        StaffQualification.ChildAndYouthCare => Words.Of("Child and youth care diploma or degree (school age groups)"),
        StaffQualification.RecreationAndLeisure => Words.Of("Recreation and leisure diploma or degree (school age groups)"),
        StaffQualification.OntarioCertifiedTeacher => Words.Of("Ontario certified teacher (school age groups)"),
        StaffQualification.EarlyChildhoodEducatorLevel1 => Words.Of("Level 1 early childhood educator"),
        StaffQualification.EarlyChildhoodEducatorLevel2 => Words.Of("Level 2 early childhood educator"),
        StaffQualification.EarlyChildhoodEducatorLevel3 => Words.Of("Level 3 early childhood educator"),
        _ => qualification.ToString(),
    };

    /// <summary>What the number kept with a qualification is.</summary>
    public static string ReferenceText(StaffQualification qualification) => qualification switch
    {
        StaffQualification.RegisteredEarlyChildhoodEducator => Words.Of("College registration number"),
        _ when StaffQualifications.LevelOf(qualification) is not null => Words.Of("Certificate number"),
        _ => Words.Of("Reference"),
    };

    /// <summary>Whether this kind of adult counts toward a ratio at all (ratio specification, R3; the supervisor within R4).</summary>
    public static bool CountsTowardRatios(StaffKind kind) =>
        kind is StaffKind.Employee or StaffKind.Supervisor or StaffKind.StudentEmployee or StaffKind.DutyParent;

    /// <summary>The same for the Staff page: in Alberta a parent volunteer does in preschool care alone.</summary>
    public static string CountsText(StaffKind kind, string province) =>
        kind == StaffKind.DutyParent && province == Provinces.Alberta ? Words.Of("In preschool care only")
        : CountsTowardRatios(kind) ? Words.Of("Yes")
        : Words.Of("[yes or no] No");

    /// <summary>
    /// "5 current staff, 3 qualified.", or in Alberta how many hold each level: "5 current staff: 1 at
    /// Level 3, 2 at Level 2, 1 at Level 1."
    /// </summary>
    public static string SummaryText(CentreStaff centre)
    {
        ArgumentNullException.ThrowIfNull(centre);
        int At(StaffQualification level) => centre.Current.Count(s => s.Qualification == level);
        return (centre.Province, centre.Current.Count) switch
        {
            (Provinces.Alberta, 1) => Words.Of("1 current staff member: {0} at Level 3, {1} at Level 2, {2} at Level 1.",
                At(StaffQualification.EarlyChildhoodEducatorLevel3), At(StaffQualification.EarlyChildhoodEducatorLevel2), At(StaffQualification.EarlyChildhoodEducatorLevel1)),
            (Provinces.Alberta, var count) => Words.Of("{0} current staff: {1} at Level 3, {2} at Level 2, {3} at Level 1.", count,
                At(StaffQualification.EarlyChildhoodEducatorLevel3), At(StaffQualification.EarlyChildhoodEducatorLevel2), At(StaffQualification.EarlyChildhoodEducatorLevel1)),
            (_, 1) => Words.Of("1 current staff member, {0} qualified.", centre.Qualified),
            (_, var count) => Words.Of("{0} current staff, {1} qualified.", count, centre.Qualified),
        };
    }

    /// <summary>
    /// Whether the form asks if someone is under 18, and whether they take the supervisor's place:
    /// where the rules about who is on duty turn on it (Alberta, <see cref="StaffingGuard"/>).
    /// </summary>
    public static bool AsksWhoIsOnDuty(string province) => province == Provinces.Alberta;

    /// <summary>Who can be designated to take the supervisor's place: "a staff member" (Schedule 1, s. 26(2) and (4)), so not a volunteer.</summary>
    public static bool CanStandIn(StaffKind kind, string province) =>
        AsksWhoIsOnDuty(province) && kind is StaffKind.Employee or StaffKind.Other;

    /// <param name="province">The province of the centre they work at from now on.</param>
    private static void Apply(StaffMember member, StaffInput input, string province, DateOnly today)
    {
        member.FullName = Clean(input.FullName, "the staff member's name", StaffMember.MaxNameLength, required: true)!;
        member.Phone = Clean(input.Phone, "the phone number", StaffMember.MaxPhoneLength);
        var email = Clean(input.Email, "the email address", StaffMember.MaxEmailLength);
        if (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _))
        {
            throw new StaffRefusedException(Words.Of("Check the email address."));
        }
        member.Email = email;
        if (!KindsIn(province).Contains(input.Kind) || !QualificationsIn(province).Contains(input.Qualification))
        {
            throw new StaffRefusedException(Words.Of("Choose a kind of staff and a qualification from the lists."));
        }
        member.Kind = input.Kind;
        member.Qualification = input.Qualification;
        member.QualificationReference = input.Qualification == StaffQualification.None
            ? null
            : Clean(input.QualificationReference, "the registration number or reference", StaffMember.MaxReferenceLength);
        if (input.StartDate is { } start && input.EndDate is { } end && end < start)
        {
            throw new StaffRefusedException(Words.Of("The last day can't be before the first day."));
        }
        member.StartDate = input.StartDate;
        member.EndDate = input.EndDate;

        var eighteen = AsksWhoIsOnDuty(province) ? input.TurnsEighteenOn : null;
        if (eighteen is { } birthday && birthday.AddYears(AlbertaStaffRules.YoungestEducatorAge - 18) > (input.StartDate > today ? input.StartDate.Value : today)
            && AlbertaStaffRules.IsEducator(input.Kind))
        {
            throw new StaffRefusedException(Words.Of("An educator is 16 or older (Alta. Reg. 143/2008, Schedule 1, s. 1). Check the day they turn 18, or choose another kind of staff."));
        }
        member.TurnsEighteenOn = eighteen;
        member.StandsInForSupervisor = input.StandsInForSupervisor && CanStandIn(input.Kind, province);
    }

    private void RequireManager(Guid centreId)
    {
        if (!StaffAccess.CanManage(currentUser.User, centreId))
        {
            throw new StaffRefusedException(Words.Of("You can't change staff records at that centre."));
        }
    }

    private static string? Clean(string? value, string what, int maxLength, bool required = false)
    {
        try
        {
            var cleaned = ChildRules.CleanName(value, what, maxLength, required);
            return cleaned.Length == 0 ? null : cleaned;
        }
        catch (ChildrenRefusedException refused)
        {
            throw new StaffRefusedException(refused.Message);
        }
    }
}
