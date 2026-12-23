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
    /// Sends one daily report entry (Milestone 1.3, task 2), on the same terms as
    /// <see cref="SaveAsync"/>. The screen sends report entries and attendance entries in the
    /// order they were made, so a child's check-in reaches the store before their first entry.
    /// </summary>
    Task<ClassroomSaveResult> SaveReportAsync(ReportEntryRecord entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a photo and the children in it (Milestone 1.4, task 2). Photos need a connection
    /// (docs/design/phase-1-spike.md, section 3): the screen waits for the answer. Sending the same
    /// photo again is safe.
    /// </summary>
    Task<ClassroomSaveResult> SavePhotoAsync(ClassroomPhotoUpload photo, CancellationToken cancellationToken = default);

    /// <summary>Takes a photo out, for one taken or tagged by mistake (Milestone 1.4, task 2).</summary>
    Task<ClassroomSaveResult> RemovePhotoAsync(Guid photoId, CancellationToken cancellationToken = default);

    /// <summary>
    /// A child's conversation with their family, oldest first (Milestone 1.5, task 1). Opening it
    /// marks the family's messages read for the centre. Messages need a connection.
    /// </summary>
    Task<IReadOnlyList<ConversationMessage>> LoadMessagesAsync(Guid childId, CancellationToken cancellationToken = default);

    /// <summary>Sends a reply to a child's family (Milestone 1.5, task 1); they get it by email too.</summary>
    Task<ClassroomSaveResult> SendMessageAsync(Guid childId, string text, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends an incident report about a child (Milestone 1.6, task 1). Incident reports need a
    /// connection (docs/design/phase-1-spike.md, section 3): the screen waits for the answer.
    /// Sending the same report again is safe.
    /// </summary>
    Task<ClassroomSaveResult> SaveIncidentAsync(IncidentRecord incident, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a dose of medication given to a child (Milestone 1.6, task 5), against one of the
    /// child's authorizations for the day. Medication needs a connection
    /// (docs/design/phase-1-spike.md, section 3): the screen waits for the answer. Sending the same
    /// dose again is safe.
    /// </summary>
    Task<ClassroomSaveResult> SaveDoseAsync(MedicationDoseRecord dose, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends an observation of one or more children (Milestone 3.1, task 2), with a new photo of
    /// them when one was taken. Observations need a connection, like photos: the screen waits for
    /// the answer. Sending the same observation again is safe.
    /// </summary>
    Task<ClassroomSaveResult> SaveObservationAsync(ClassroomObservation observation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends what staff found out about a child who isn't here, or still is: what the family said, or that
    /// nobody answered (gaps in the plan, task 2). It needs a connection, as the office and the other
    /// tablets are waiting for it: the screen waits for the answer. Sending the same one again is safe.
    /// </summary>
    Task<ClassroomSaveResult> SaveNoticeAsync(AttendanceNoticeRecord notice, CancellationToken cancellationToken = default);

    /// <summary>
    /// Says that the staff member who unlocked the tablet read a child's individualized plan (gaps in the
    /// plan, task 6). Reading it works without a connection; this needs one, as it is for the plan as the
    /// office has it now: the screen waits for the answer. Sending it again is safe.
    /// </summary>
    /// <param name="staffMemberId">Whom the screen named. Someone else may have unlocked the tablet since, and then it is refused.</param>
    Task<ClassroomSaveResult> ReadPlanAsync(Guid planId, Guid staffMemberId, CancellationToken cancellationToken = default);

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
/// <param name="Reports">The day's stored daily report entries, corrections included (Milestone 1.3, task 2).</param>
/// <param name="Menu">The centre's menu for the day, which pre-fills meal entries (Milestone 1.3, task 3).</param>
/// <param name="DayPhotos">The day's photos, in the order they were taken (Milestone 1.4, task 2).</param>
/// <param name="Unread">How many messages from each child's family the centre hasn't opened (Milestone 1.5, task 1).</param>
/// <param name="DayIncidents">The incident reports of the day, in the order they happened (Milestone 1.6, task 1).</param>
/// <param name="DayMedications">Each child's medication authorizations that cover the day and aren't ended (Milestone 1.6, task 5).</param>
/// <param name="DayDoses">The doses given that day, in the order they were given (Milestone 1.6, task 5).</param>
/// <param name="EmergencyRecords">Every child's emergency record, where the centre's province asks for a portable one (Alberta plan, task 8); null elsewhere, and in a copy made before that.</param>
/// <param name="Notices">What families said about the day, and the calls nobody answered (gaps in the plan, task 2); null in a copy made before that.</param>
/// <param name="Outings">The outings of the day and the days after, the regular ones, and who may go (gaps in the plan, task 5); null in a copy made before that.</param>
/// <param name="Plans">The children's individualized plans (gaps in the plan, task 6); null in a copy made before that.</param>
/// <param name="Calendar">What the centre's calendar has for the day and the days after (gaps in the plan, task 7); null in a copy made before that.</param>
public sealed record ClassroomDay(
    Guid CentreId, string CentreName, DateOnly Date, string TimeZoneId, ProgramDay Program,
    IReadOnlyList<ClassroomRoom> Rooms, IReadOnlyList<ClassroomChild> Children, IReadOnlyList<ClassroomStaff> Staff,
    GuardRules Rules, Guid? UnlockedBy, IReadOnlyList<AttendanceRecord> Events,
    IReadOnlyList<ReportEntryRecord>? Reports = null, IReadOnlyList<MenuMeal>? Menu = null,
    IReadOnlyList<ClassroomPhoto>? DayPhotos = null, IReadOnlyDictionary<Guid, int>? Unread = null,
    IReadOnlyList<IncidentRecord>? DayIncidents = null, IReadOnlyList<ClassroomMedication>? DayMedications = null,
    IReadOnlyList<MedicationDoseRecord>? DayDoses = null, IReadOnlyList<EmergencyRecord>? EmergencyRecords = null,
    IReadOnlyList<AttendanceNoticeRecord>? Notices = null, IReadOnlyList<ClassroomOuting>? Outings = null,
    IReadOnlyList<ClassroomPlan>? Plans = null, IReadOnlyList<CalendarEntry>? Calendar = null)
{
    /// <summary>
    /// What the calendar has for today, a line each: about one room, or about the whole centre and any of
    /// its rooms, which are then named.
    /// </summary>
    public IReadOnlyList<string> CalendarLines(Guid? roomId = null) =>
        [.. new CentreCalendar(Calendar ?? []).Entries
            .Where(e => e.IsOn(Date) && (roomId is null || e.IsAbout(roomId)))
            .Select(e => roomId is null ? CalendarWords.WithRooms(CalendarWords.Today(e), e, Rooms.Select(r => (r.Id, r.Name))) : CalendarWords.Today(e))];

    /// <summary>The next days after today on which a room isn't as usual, a line each. Events are left out: today's show on their day.</summary>
    public IReadOnlyList<string> ComingClosings(Guid roomId) =>
        [.. new CentreCalendar(Calendar ?? []).Entries
            .Where(e => e.FirstDay > Date && e.Kind != CalendarKind.Event && e.IsAbout(roomId))
            .Select(e => CalendarWords.Line(e, Date))];

    /// <summary>A child's individualized plan, or null when they have none.</summary>
    public ClassroomPlan? PlanOf(Guid childId) => Plans?.FirstOrDefault(p => p.ChildId == childId);

    /// <summary>What stands about a child today.</summary>
    public DayNotices NoticesOf(Guid childId) => Notices is null ? DayNotices.None : DayNotices.On(Notices.Where(n => n.ChildId == childId), Date);

    /// <summary>A room's outings, the first one first.</summary>
    public IReadOnlyList<ClassroomOuting> OutingsOf(Guid roomId) => (Outings ?? []).Where(o => o.RoomIds.Contains(roomId)).ToList();

    public IReadOnlyList<IncidentRecord> Incidents => DayIncidents ?? [];

    public IReadOnlyList<ClassroomMedication> Medications => DayMedications ?? [];

    public IReadOnlyList<MedicationDoseRecord> Doses => DayDoses ?? [];

    private static readonly IReadOnlyDictionary<Guid, int> NoneUnread = new Dictionary<Guid, int>();

    public IReadOnlyDictionary<Guid, int> UnreadMessages => Unread ?? NoneUnread;

    public IReadOnlyList<ReportEntryRecord> ReportEntries => Reports ?? [];

    public IReadOnlyList<MenuMeal> TodaysMenu => Menu ?? [];

    public IReadOnlyList<ClassroomPhoto> Photos => DayPhotos ?? [];
}

/// <summary>
/// A photo as the tablet sends it (Milestone 1.4, task 2). The tablet makes <paramref name="Id"/>
/// and keeps it while it retries; <paramref name="Image"/> is the file as chosen or taken.
/// </summary>
public sealed record ClassroomPhotoUpload(
    Guid Id, DateTimeOffset TakenAtUtc, Guid? RoomId, IReadOnlyList<Guid> ChildIds, string? Caption, byte[] Image);

/// <summary>
/// An observation as the tablet sends it (Milestone 3.1, task 2): what an educator saw the
/// children do, the foundations of "How does learning happen?" it shows, and whether their
/// families see it. The tablet makes <paramref name="Id"/> and keeps it while it retries. The day
/// is the centre's local day at <paramref name="ObservedAtUtc"/>. <paramref name="Photo"/> is a new
/// photo of the same children, stored first through the photo rules.
/// </summary>
public sealed record ClassroomObservation(
    Guid Id, DateTimeOffset ObservedAtUtc, Guid? RoomId, IReadOnlyList<Guid> ChildIds, string Text, LearningFoundation Foundations,
    bool SharedWithFamily, ClassroomPhotoUpload? Photo = null);

/// <summary>
/// One message in a child's conversation with their family (Milestone 1.5, task 1): from a guardian
/// or from the centre, with who wrote it as the other side sees it.
/// </summary>
public sealed record ConversationMessage(Guid Id, DateTimeOffset SentAtUtc, bool FromFamily, string SenderName, string Text);

/// <summary>One of the day's photos as the classroom screens show it.</summary>
/// <param name="Url">A short-lived link to the image, made for this device.</param>
public sealed record ClassroomPhoto(
    Guid Id, DateTimeOffset TakenAtUtc, string? Caption, IReadOnlyList<Guid> ChildIds, string? Url,
    IReadOnlyList<ClassroomPhotoReaction>? Reactions = null);

/// <summary>
/// A guardian's like (no text) or comment on a photo (Milestone 1.4, task 4), and the child whose
/// family it came from. The centre's staff see every family's; families see only their own.
/// </summary>
public sealed record ClassroomPhotoReaction(Guid ChildId, string Name, string? Text, DateTimeOffset AtUtc);

/// <summary>
/// A guardian's authorization to give a child a medication on the day (Milestone 1.6, task 5):
/// what, how much, and the times of day, in the centre's local time.
/// </summary>
public sealed record ClassroomMedication(
    Guid Id, Guid ChildId, string Medication, string Amount, IReadOnlyList<TimeOnly> Times, string? Instructions);

/// <summary>One meal on the day's menu: what is served for lunch, for example.</summary>
public sealed record MenuMeal(MealKind Meal, string Food);

/// <param name="SleepCheckMinutes">How often each sleeping child is checked, from the centre's sleep policy; null for no timed checks (Milestone 1.6, task 3).</param>
public sealed record ClassroomRoom(
    Guid Id, string Name, AgeGroup AgeGroup, int LicensedCapacity, RestPeriod? RestPeriod = null, int? SleepCheckMinutes = null);

/// <param name="RoomId">The child's own room, or null when none is set.</param>
/// <param name="Pickup">The people linked to the child for pickup: who may, who isn't on the list, and who may not.</param>
/// <param name="NoPhotos">The family hasn't agreed to photos being shared (Milestone 1.4, task 1).</param>
/// <param name="Leaving">The parent's permissions to leave with nobody from the pickup list (Alberta plan, task 18); null in a copy made before that.</param>
/// <param name="Usual">The visits the child usually makes today: none on a day they don't come, and null when nobody recorded their usual week.</param>
public sealed record ClassroomChild(
    Guid Id, string Name, Guid? RoomId, DateOnly DateOfBirth, IReadOnlyList<HealthBadge> Badges, string? PhotoUrl = null,
    IReadOnlyList<PickupPerson>? Pickup = null, bool NoPhotos = false, IReadOnlyList<MayLeave>? Leaving = null,
    IReadOnlyList<DayVisit>? Usual = null)
{
    /// <summary>Whether the child isn't expected today at all, by their usual week.</summary>
    public bool IsNotDueToday => Usual is { Count: 0 };

    /// <summary>The parent's permission to leave for school, or on their own; null when there is none.</summary>
    public MayLeave? MayLeaveFor(LeavingFor leavesFor) => Leaving?.FirstOrDefault(l => l.LeavesFor == leavesFor);

    public IReadOnlyList<PickupPerson> PickupList => Pickup ?? [];

    /// <summary>The names of anyone who must never be given the child, for the red flag.</summary>
    public IReadOnlyList<string> MayNotPickUp => PickupList.Where(p => p.Status == PickupStatus.MayNotPickUp).Select(p => p.Name).ToList();
}

/// <summary>
/// A parent's permission for a child to leave with nobody from the pickup list (Alberta plan, task
/// 18): for school, or on their own.
/// </summary>
/// <param name="At">The centre's local time: for school, about when they leave; on their own, the earliest they may.</param>
/// <param name="How">What staff should know: which school and bus, or who walks with them.</param>
/// <param name="AllowedBy">Who in the family allowed it, and how.</param>
public sealed record MayLeave(LeavingFor LeavesFor, TimeOnly At, string? How, string AllowedBy)
{
    /// <summary>Whether the child may go at a local time. The time for school says about when, so it holds nobody back.</summary>
    public bool Allows(TimeOnly local) => LeavesFor == LeavingFor.School || local >= At;
}

/// <summary>Whether a person may collect a child (Milestone 1.1's pickup list).</summary>
public enum PickupStatus
{
    /// <summary>Staff may release the child to this person.</summary>
    MayPickUp,

    /// <summary>Linked to the child but not on the pickup list: staff check with a guardian first.</summary>
    NotOnPickupList,

    /// <summary>Must never be given the child, for example by court order.</summary>
    MayNotPickUp,
}

/// <summary>One person on a child's pickup list, or whom a parent named for today only, as the check-out panel shows them.</summary>
/// <param name="ContactId">What a check-out carries: the contact's id, or for someone named for today the id of the parent's word.</param>
/// <param name="Note">Why, for a restriction: for example "Court order of March 3, 2026".</param>
/// <param name="PhotoUrl">A short-lived link to their photo, made for this tablet, or null.</param>
/// <param name="NamedBy">The parent who named them, for someone who isn't on the pickup list and may pick the child up today only (gaps in the plan, task 2).</param>
public sealed record PickupPerson(
    Guid ContactId, string Name, string Relationship, PickupStatus Status,
    string? Note = null, string? Phone = null, string? PhotoUrl = null, string? NamedBy = null);

/// <param name="Kind">What the person is for counting (ratio-spec R3).</param>
/// <param name="IsQualified">Whether they count toward the share of qualified staff: in Alberta, Level 2 or higher.</param>
/// <param name="IsAdult">Whether they are 18 or older: known only where the rules ask (Alberta). A tablet's copy made before that leaves it out.</param>
/// <param name="MayBeAlone">Whether they may be alone with the children (<see cref="AdultInRoom.MayBeAlone"/>). The tablet isn't told why not.</param>
public sealed record ClassroomStaff(Guid Id, string Name, AdultKind Kind, bool IsQualified, bool IsAdult = true, bool MayBeAlone = true);

/// <summary>
/// One thing an educator did, as the tablet sends it. The tablet makes <paramref name="Id"/> and
/// keeps it while it retries, and <paramref name="OccurredAtUtc"/> is the tablet's clock when it
/// happened (phase-1 spike, section 2, rule 2).
/// </summary>
/// <param name="PickedUpBy">For a check-out, who the child was released to (<see cref="PickupPerson.ContactId"/>).</param>
/// <param name="LeftFor">For a check-out with nobody from the pickup list, where the child went (Alberta plan, task 18).</param>
public sealed record ClassroomEntry(
    Guid Id, AttendanceKind Kind, DateTimeOffset OccurredAtUtc,
    Guid? ChildId = null, Guid? StaffMemberId = null, Guid? RoomId = null, string? Note = null, Guid? PickedUpBy = null,
    LeavingFor? LeftFor = null)
{
    public AttendanceRecord ToRecord(DateTimeOffset receivedAtUtc) =>
        new(Id, Kind, OccurredAtUtc, receivedAtUtc, ChildId, StaffMemberId, RoomId, LeftFor: LeftFor);
}

/// <summary>The store's answer: saved (now or before), or refused for a reason that sending again won't fix.</summary>
public sealed record ClassroomSaveResult(bool Saved, string? Reason = null)
{
    public static readonly ClassroomSaveResult Ok = new(true);

    public static ClassroomSaveResult Refuse(string reason) => new(false, reason);
}
