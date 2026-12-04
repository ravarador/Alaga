using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Children;

namespace Alaga.Shared.Classroom;

/// <summary>
/// Where the classroom screens get a centre's day and send what educators do (Milestone 1.2,
/// task 5; docs/design/phase-1-spike.md, section 2, rule 1). The web app implements it against
/// the server for the tablet that is unlocked; the app in 1.7 implements it against a local store
/// that syncs. The screens never touch the database.
/// </summary>
public interface IClassroomStore
{
    /// <summary>
    /// The unlocked tablet's centre today: its rooms, children, staff, the rules in force and the
    /// attendance events stored so far. Throws <see cref="ClassroomLockedException"/> when the
    /// tablet is locked or revoked.
    /// </summary>
    Task<ClassroomDay> LoadDayAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends one entry. Sending the same entry again is safe: the store keeps the first. Throws
    /// <see cref="ClassroomLockedException"/> when the tablet is locked or revoked, and any other
    /// exception when the entry couldn't be sent and should be tried again.
    /// </summary>
    Task<ClassroomSaveResult> SaveAsync(ClassroomEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Calls <paramref name="onChanged"/> when the centre's attendance changes on another device,
    /// until the result is disposed (Milestone 1.2, task 6). The screen then loads the day again.
    /// A store that can't tell returns a watcher that never calls.
    /// </summary>
    IDisposable WatchChanges(Func<Task> onChanged);
}

/// <summary>The tablet was locked or revoked: the screen goes back to the lock screen.</summary>
public sealed class ClassroomLockedException(string message) : Exception(message);

/// <summary>A centre's day as the classroom screens need it.</summary>
/// <param name="Date">The local date at the centre.</param>
/// <param name="TimeZoneId">The centre's time zone, for local times and the reduced-ratio windows.</param>
/// <param name="UnlockedBy">The staff member who unlocked the tablet, or null.</param>
/// <param name="Events">The day's stored attendance events.</param>
public sealed record ClassroomDay(
    Guid CentreId, string CentreName, DateOnly Date, string TimeZoneId, ProgramDay Program,
    IReadOnlyList<ClassroomRoom> Rooms, IReadOnlyList<ClassroomChild> Children, IReadOnlyList<ClassroomStaff> Staff,
    GuardRules Rules, Guid? UnlockedBy, IReadOnlyList<AttendanceRecord> Events);

public sealed record ClassroomRoom(Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity, RestPeriod? RestPeriod = null);

/// <param name="RoomId">The child's own room, or null when none is set.</param>
public sealed record ClassroomChild(
    Guid Id, string Name, Guid? RoomId, DateOnly DateOfBirth, IReadOnlyList<HealthBadge> Badges, string? PhotoUrl = null);

/// <param name="Kind">What the person is for counting (ratio-spec R3).</param>
public sealed record ClassroomStaff(Guid Id, string Name, AdultKind Kind, bool IsQualified);

/// <summary>
/// One thing an educator did, as the tablet sends it. The tablet makes <paramref name="Id"/> and
/// keeps it while it retries, and <paramref name="OccurredAtUtc"/> is the tablet's clock when it
/// happened (phase-1 spike, section 2, rule 2).
/// </summary>
public sealed record ClassroomEntry(
    Guid Id, AttendanceKind Kind, DateTimeOffset OccurredAtUtc,
    Guid? ChildId = null, Guid? StaffMemberId = null, Guid? RoomId = null, string? Note = null)
{
    public AttendanceRecord ToRecord(DateTimeOffset receivedAtUtc) =>
        new(Id, Kind, OccurredAtUtc, receivedAtUtc, ChildId, StaffMemberId, RoomId);
}

/// <summary>The store's answer: saved (now or before), or refused for a reason that sending again won't fix.</summary>
public sealed record ClassroomSaveResult(bool Saved, string? Reason = null)
{
    public static readonly ClassroomSaveResult Ok = new(true);

    public static ClassroomSaveResult Refuse(string reason) => new(false, reason);
}
