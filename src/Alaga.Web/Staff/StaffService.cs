using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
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
    DateOnly? StartDate, DateOnly? EndDate, bool IsCurrent, bool HasPin = false);

public sealed record CentreStaff(Guid CentreId, string CentreName, IReadOnlyList<StaffRow> Current, IReadOnlyList<StaffRow> Former)
{
    /// <summary>Current staff who hold any qualification in O. Reg. 137/15, s. 54.</summary>
    public int Qualified => Current.Count(s => s.Qualification != StaffQualification.None);
}

public sealed record StaffInput(
    Guid CentreId, string? FullName, string? Phone, string? Email,
    StaffKind Kind, StaffQualification Qualification, string? QualificationReference,
    DateOnly? StartDate, DateOnly? EndDate);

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
                s.StartDate, s.EndDate, s.IsCurrent(todays[s.CentreId]), s.PinHash != null))
            .ToList();

        return centres
            .Select(c => new CentreStaff(
                c.Id, c.Name,
                staff.Where(s => s.CentreId == c.Id && s.IsCurrent).ToList(),
                staff.Where(s => s.CentreId == c.Id && !s.IsCurrent).ToList()))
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
        Apply(member, input);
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
            if (!await db.Centres.AnyAsync(c => c.Id == input.CentreId, cancellationToken))
            {
                throw new StaffRefusedException(Words.Of("That centre wasn't found."));
            }
            member.CentreId = input.CentreId;
        }
        Apply(member, input);
        await db.SaveChangesAsync(cancellationToken);
    }

    public static string KindText(StaffKind kind) => kind switch
    {
        StaffKind.Employee => Words.Of("Employee"),
        StaffKind.Supervisor => Words.Of("Supervisor"),
        StaffKind.StudentEmployee => Words.Of("Student who is an employee"),
        StaffKind.StudentOrVolunteer => Words.Of("Student or volunteer (not an employee)"),
        StaffKind.ResourceConsultant => Words.Of("Resource consultant"),
        StaffKind.DutyParent => Words.Of("Duty parent (co-operative)"),
        StaffKind.Other => Words.Of("Other staff, such as a cook"),
        _ => kind.ToString(),
    };

    public static string QualificationText(StaffQualification qualification) => qualification switch
    {
        StaffQualification.None => Words.Of("Not qualified"),
        StaffQualification.RegisteredEarlyChildhoodEducator => Words.Of("Registered early childhood educator (RECE)"),
        StaffQualification.DirectorApproved => Words.Of("Approved by a Ministry director"),
        StaffQualification.ChildAndYouthCare => Words.Of("Child and youth care diploma or degree (school age groups)"),
        StaffQualification.RecreationAndLeisure => Words.Of("Recreation and leisure diploma or degree (school age groups)"),
        StaffQualification.OntarioCertifiedTeacher => Words.Of("Ontario certified teacher (school age groups)"),
        _ => qualification.ToString(),
    };

    /// <summary>Whether this kind of adult counts toward a ratio at all (ratio specification, R3; the supervisor within R4).</summary>
    public static bool CountsTowardRatios(StaffKind kind) =>
        kind is StaffKind.Employee or StaffKind.Supervisor or StaffKind.StudentEmployee or StaffKind.DutyParent;

    private void Apply(StaffMember member, StaffInput input)
    {
        member.FullName = Clean(input.FullName, "the staff member's name", StaffMember.MaxNameLength, required: true)!;
        member.Phone = Clean(input.Phone, "the phone number", StaffMember.MaxPhoneLength);
        var email = Clean(input.Email, "the email address", StaffMember.MaxEmailLength);
        if (email is not null && !System.Net.Mail.MailAddress.TryCreate(email, out _))
        {
            throw new StaffRefusedException(Words.Of("Check the email address."));
        }
        member.Email = email;
        if (!Enum.IsDefined(input.Kind) || !Enum.IsDefined(input.Qualification))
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
