using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;
using Alaga.Web.Attendance;
using Alaga.Web.Children;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Classroom;

/// <summary>
/// The classroom store on the web (Milestone 1.2, task 5): the unlocked tablet's centre, read and
/// written on the server through the signed-in tenant scope. Every call checks that the tablet
/// session is still valid, so a tablet revoked or a PIN removed stops working at the next tap,
/// not only at the next page load. Entries go through <see cref="AttendanceService"/>, which keeps
/// the first copy of an entry sent twice and audits it under the staff member and the tablet.
/// </summary>
public sealed class ServerClassroomStore(
    IDbContextFactory<AlagaDbContext> dbFactory,
    CurrentUser currentUser,
    AttendanceService attendance,
    TabletService tablets,
    ClassroomChanges? changes = null) : IClassroomStore
{
    private const string LockedMessage = "This tablet was locked or is no longer registered.";

    public async Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default)
    {
        var centreId = await RequireSessionAsync(cancellationToken);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new ClassroomLockedException(LockedMessage);
        var today = attendance.TodayAt(centre);

        var rooms = await db.Rooms.AsNoTracking()
            .Where(r => r.CentreId == centreId)
            .OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.AgeGroup, r.LicensedCapacity, r.RestPeriodStartsAt, r.RestPeriodMinutes })
            .ToListAsync(cancellationToken);
        var children = await db.Children.AsNoTracking()
            .Where(c => c.CentreId == centreId)
            .Select(c => new
            {
                c.Id, c.FirstName, c.LastName, c.PreferredName, c.RoomId, c.DateOfBirth,
                Alerts = c.HealthAlerts.Select(a => new { a.Name, a.IsSevere, a.Kind }).ToList(),
            })
            .ToListAsync(cancellationToken);
        // Other staff, such as a cook, don't sign in to a room (a known gap for R6).
        var staff = await db.Staff.AsNoTracking()
            .Where(s => s.CentreId == centreId && s.Kind != StaffKind.Other && (s.EndDate == null || s.EndDate >= today))
            .OrderBy(s => s.FullName)
            .Select(s => new { s.Id, s.FullName, s.Kind, s.Qualification })
            .ToListAsync(cancellationToken);
        var pack = await db.RulePacks.AsNoTracking()
            .Include(p => p.RatioRules)
            .Where(p => p.Province == centre.Province && p.EffectiveFrom <= today && (p.EffectiveTo == null || p.EffectiveTo >= today))
            .OrderByDescending(p => p.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException($"No rule pack covers {centre.Province} on {today:yyyy-MM-dd}.");

        var day = await attendance.DayAsync(centreId, today, cancellationToken);
        return new ClassroomDay(
            centre.Id, centre.Name, today, centre.TimeZoneId,
            new ProgramDay(centre.OpensAt, centre.ClosesAt, centre.IsOpen24Hours),
            rooms.Select(r => new ClassroomRoom(
                r.Id, r.Name, r.AgeGroup, r.LicensedCapacity,
                r is { RestPeriodStartsAt: { } starts, RestPeriodMinutes: { } minutes } ? new RestPeriod(starts, minutes) : null)).ToList(),
            children
                .Select(c => new ClassroomChild(
                    c.Id,
                    $"{(string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName)} {c.LastName}",
                    c.RoomId, c.DateOfBirth,
                    ChildrenService.BadgesFor(c.Alerts.Select(a => (a.Name, a.IsSevere, a.Kind)))))
                .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            staff.Select(s => new ClassroomStaff(s.Id, s.FullName, AdultKindOf(s.Kind), s.Qualification != StaffQualification.None)).ToList(),
            GuardRuleBook.ToGuardRules(pack, pack.RatioRules),
            TabletClaims.StaffMemberIdOf(currentUser.User),
            day.Events);
    }

    public async Task<ClassroomSaveResult> SaveAsync(ClassroomEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var centreId = await RequireSessionAsync(cancellationToken);
        var result = await attendance.RecordAsync(
            new AttendanceInput(
                entry.Id, centreId, entry.Kind, entry.OccurredAtUtc,
                entry.ChildId, entry.StaffMemberId, entry.RoomId, entry.Note),
            cancellationToken);
        return result.Outcome == AttendanceOutcome.Refused
            ? ClassroomSaveResult.Refuse(result.Reason ?? "The server refused it.")
            : ClassroomSaveResult.Ok;
    }

    public IDisposable WatchChanges(Func<Task> onChanged)
    {
        ArgumentNullException.ThrowIfNull(onChanged);
        return changes is not null && TabletClaims.CentreIdOf(currentUser.User) is { } centreId
            ? changes.Watch(centreId, onChanged)
            : NoWatcher.Instance;
    }

    private sealed class NoWatcher : IDisposable
    {
        public static readonly NoWatcher Instance = new();

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// What a staff member is for counting (ratio-spec R3). The staff record has one kind for a
    /// student who isn't an employee and a volunteer; both never count and are never left alone
    /// with children, so the guard treats them as a volunteer.
    /// </summary>
    public static AdultKind AdultKindOf(StaffKind kind) => kind switch
    {
        StaffKind.Employee => AdultKind.Employee,
        StaffKind.Supervisor => AdultKind.Supervisor,
        StaffKind.StudentEmployee => AdultKind.EmployeeStudent,
        StaffKind.DutyParent => AdultKind.DutyParent,
        StaffKind.ResourceConsultant => AdultKind.ResourceConsultant,
        StaffKind.StudentOrVolunteer => AdultKind.Volunteer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind of staff doesn't sign in to a room."),
    };

    /// <summary>The centre of the tablet unlocked now, or <see cref="ClassroomLockedException"/>.</summary>
    private async Task<Guid> RequireSessionAsync(CancellationToken cancellationToken)
    {
        var user = currentUser.User;
        if (TabletClaims.CentreIdOf(user) is not { } centreId || !await tablets.IsSessionValidAsync(user, cancellationToken))
        {
            throw new ClassroomLockedException(LockedMessage);
        }
        return centreId;
    }
}
