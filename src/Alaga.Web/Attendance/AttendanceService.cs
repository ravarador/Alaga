using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Children;
using Alaga.Web.Classroom;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Attendance;

/// <summary>
/// One attendance event as a device sends it (Milestone 1.2, task 3). The device makes
/// <paramref name="EventId"/> and keeps it while it retries, so sending twice is safe.
/// </summary>
/// <param name="OccurredAtUtc">When it happened, by the device's clock.</param>
/// <param name="PickedUpBy">
/// For a check-out, who the child was released to: a contact on the pickup list, by its id, or someone a
/// parent named for that day, by the id of their word (gaps in the plan, task 2).
/// </param>
/// <param name="LeftFor">For a check-out with nobody from the pickup list, where the child went (Alberta plan, task 18).</param>
public sealed record AttendanceInput(
    Guid EventId, Guid CentreId, AttendanceKind Kind, DateTimeOffset OccurredAtUtc,
    Guid? ChildId = null, Guid? StaffMemberId = null, Guid? RoomId = null,
    string? Note = null, Guid? UndoesEventId = null, Guid? PickedUpBy = null, LeavingFor? LeftFor = null);

public enum AttendanceOutcome
{
    /// <summary>Stored now.</summary>
    Stored,

    /// <summary>Stored before, from an earlier send of the same event: nothing more to do.</summary>
    AlreadyStored,

    /// <summary>Not stored, for the reason given. Sending it again won't help.</summary>
    Refused,
}

/// <summary>The server's answer to one event. A device clears an event from its queue on Stored or AlreadyStored.</summary>
public sealed record AttendanceResult(AttendanceOutcome Outcome, string? Reason = null)
{
    public static AttendanceResult Refuse(string reason) => new(AttendanceOutcome.Refused, reason);
}

/// <summary>A centre's attendance on one day: its events in order, and who is where after them.</summary>
public sealed record AttendanceDay(Guid CentreId, DateOnly Date, IReadOnlyList<AttendanceRecord> Events, Presence Presence);

/// <summary>Who checks a child in or out themselves, at the centre's door (<see cref="DoorService"/>).</summary>
/// <param name="TabletId">The tablet that showed them its code.</param>
/// <param name="ContactId">The guardian, as the child's file has them.</param>
internal sealed record ParentAtDoor(Guid TabletId, Guid ContactId);

/// <summary>Reading a centre's attendance that the signed-in person may not see.</summary>
public sealed class AttendanceRefusedException(string message) : Exception(message);

/// <summary>
/// Stores attendance events and reads a centre's day (Milestone 1.2, task 3). Owners, regional
/// managers, directors and educators record attendance for the centres their roles cover, the
/// same people who see children (<see cref="ChildrenAccess"/>), and classroom tablets of the
/// centre once a staff member unlocks them, which record the tablet and who unlocked it. A guardian at
/// the centre's door records their own child's (<see cref="DoorService"/>). Events go through the
/// tenant-scoped context, so they stay in the organisation and land in the audit log.
/// </summary>
/// <remarks>Each event stored is announced through <see cref="ClassroomChanges"/>, so open room screens at the centre refresh (task 6).</remarks>
public sealed class AttendanceService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time, ClassroomChanges? changes = null)
{
    /// <summary>
    /// How far ahead of the server's clock a device's clock may be. An event "from the future"
    /// beyond this is refused, so a tablet with a wrong clock can't put children in a room later
    /// today. Events from the past are taken whenever they arrive: a tablet that was offline sends
    /// them with their original times (phase-1 spike, section 3).
    /// </summary>
    public static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(5);

    public async Task<AttendanceResult> RecordAsync(AttendanceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return MayUse(input.CentreId)
            ? await StoreAsync(input, null, cancellationToken)
            : AttendanceResult.Refuse(Words.Of("You can't record attendance at this centre."));
    }

    /// <summary>
    /// What a guardian records about their own child at the door, once <see cref="DoorService"/> has made
    /// sure of who they are, of the child and of the tablet. It counts at once, like what staff record, and
    /// goes through the same checks.
    /// </summary>
    internal Task<AttendanceResult> RecordAtDoorAsync(AttendanceInput input, ParentAtDoor parent, CancellationToken cancellationToken) =>
        StoreAsync(input, parent, cancellationToken);

    private async Task<AttendanceResult> StoreAsync(AttendanceInput input, ParentAtDoor? parent, CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await db.AttendanceEvents.AsNoTracking().SingleOrDefaultAsync(e => e.Id == input.EventId, cancellationToken) is { } stored)
        {
            return SameEvent(stored, input, parent)
                ? new AttendanceResult(AttendanceOutcome.AlreadyStored)
                : AttendanceResult.Refuse(Words.Of("Another event was already stored with this id."));
        }

        if (await CheckAsync(db, input, cancellationToken) is { } problem)
        {
            return AttendanceResult.Refuse(problem);
        }

        var centre = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == input.CentreId, cancellationToken);
        var isNamed = input.PickedUpBy is { } by && await db.AttendanceNotices.AnyAsync(n => n.Id == by, cancellationToken);
        db.AttendanceEvents.Add(new AttendanceEvent
        {
            Id = input.EventId,
            OrganisationId = centre.OrganisationId,
            CentreId = input.CentreId,
            Kind = input.Kind,
            ChildId = input.ChildId,
            StaffMemberId = input.StaffMemberId,
            RoomId = input.RoomId,
            Note = input.Kind == AttendanceKind.ChildAbsent && !string.IsNullOrWhiteSpace(input.Note) ? input.Note.Trim() : null,
            UndoesEventId = input.UndoesEventId,
            PickedUpByContactId = isNamed ? null : input.PickedUpBy,
            PickedUpByNoticeId = isNamed ? input.PickedUpBy : null,
            LeftFor = input.LeftFor,
            OccurredAtUtc = input.OccurredAtUtc.ToUniversalTime(),
            ReceivedAtUtc = time.GetUtcNow(),
            RecordedByUserId = AlagaClaims.UserIdOf(currentUser.User),
            TabletId = parent?.TabletId ?? TabletClaims.TabletIdOf(currentUser.User),
            RecordedByStaffMemberId = TabletClaims.StaffMemberIdOf(currentUser.User),
            RecordedByContactId = parent?.ContactId,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            changes?.Publish(input.CentreId);
            return new AttendanceResult(AttendanceOutcome.Stored);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2627 })
        {
            // 2627: SQL Server's duplicate-key error. The same event arrived twice at once, and the
            // other send stored it first; or the id belongs to an event this organisation can't see.
            await using var again = await dbFactory.CreateDbContextAsync(cancellationToken);
            var other = await again.AttendanceEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == input.EventId, cancellationToken);
            return other is not null && SameEvent(other, input, parent)
                ? new AttendanceResult(AttendanceOutcome.AlreadyStored)
                : AttendanceResult.Refuse(Words.Of("Another event was already stored with this id."));
        }
    }

    /// <summary>
    /// A centre's attendance on one local day, in the centre's time zone: the day's events in the
    /// order they happened, and who is where after them.
    /// </summary>
    public async Task<AttendanceDay> DayAsync(Guid centreId, DateOnly date, CancellationToken cancellationToken = default)
    {
        if (!MayUse(centreId))
        {
            throw new AttendanceRefusedException("You can't see attendance at this centre.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await db.Centres.AsNoTracking().SingleOrDefaultAsync(c => c.Id == centreId, cancellationToken)
            ?? throw new AttendanceRefusedException("Centre not found.");
        var (from, until) = DayInUtc(date, ZoneOf(centre));
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.CentreId == centreId && e.OccurredAtUtc >= from && e.OccurredAtUtc < until)
            .ToListAsync(cancellationToken);
        // Who checked a child in or out themselves, for the tablets' and the office's lists.
        var parentIds = events.Select(e => e.RecordedByContactId).OfType<Guid>().Distinct().ToList();
        var parents = parentIds.Count == 0
            ? []
            : await db.Contacts.AsNoTracking().Where(c => parentIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, cancellationToken);
        var records = events
            .Select(e => e.ToRecord(e.RecordedByContactId is { } parent ? parents.GetValueOrDefault(parent) : null))
            .OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id)
            .ToList();
        return new AttendanceDay(centreId, date, records, AttendanceReplay.Replay(records));
    }

    /// <summary>One child's events between two instants that weren't undone, for their family's page.</summary>
    internal static async Task<List<AttendanceRecord>> EventsOfAsync(
        AlagaDbContext db, Guid centreId, Guid childId, DateTimeOffset from, DateTimeOffset until, CancellationToken cancellationToken)
    {
        var events = db.AttendanceEvents.AsNoTracking().Where(e => e.CentreId == centreId);
        var standing = await events
            .Where(e => e.ChildId == childId && e.OccurredAtUtc >= from && e.OccurredAtUtc < until)
            .Where(e => !events.Any(u => u.Kind == AttendanceKind.Undone && u.UndoesEventId == e.Id))
            .ToListAsync(cancellationToken);
        return standing.Select(e => e.ToRecord()).ToList();
    }

    /// <summary>Today's date at a centre, in its time zone.</summary>
    public DateOnly TodayAt(Centre centre)
    {
        ArgumentNullException.ThrowIfNull(centre);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), ZoneOf(centre)).DateTime);
    }

    /// <summary>
    /// The UTC instants a local day runs between. Ontario's clocks change at 2:00, so midnight
    /// always exists and the day is 23, 24 or 25 hours long.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset Until) DayInUtc(DateOnly date, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        DateTimeOffset Midnight(DateOnly day) =>
            new(TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), zone), TimeSpan.Zero);
        return (Midnight(date), Midnight(date.AddDays(1)));
    }

    /// <summary>
    /// Staff who see children at the centre, or a classroom tablet of that centre unlocked with a
    /// staff PIN (Milestone 1.2, task 4).
    /// </summary>
    private bool MayUse(Guid centreId) =>
        ChildrenAccess.CanSee(currentUser.User, centreId) || TabletClaims.CentreIdOf(currentUser.User) == centreId;

    private static TimeZoneInfo ZoneOf(Centre centre) => CentreTime.Zone(centre.TimeZoneId);

    /// <summary>A guardian's page has no time of its own: it sends an id, and the event's time is when it arrived first.</summary>
    private static bool SameEvent(AttendanceEvent stored, AttendanceInput input, ParentAtDoor? parent) =>
        stored.CentreId == input.CentreId
        && stored.Kind == input.Kind
        && stored.ChildId == input.ChildId
        && stored.StaffMemberId == input.StaffMemberId
        && stored.RoomId == input.RoomId
        && stored.UndoesEventId == input.UndoesEventId
        && (stored.PickedUpByContactId ?? stored.PickedUpByNoticeId) == input.PickedUpBy
        && stored.LeftFor == input.LeftFor
        && stored.RecordedByContactId == parent?.ContactId
        && (parent is not null || stored.OccurredAtUtc == input.OccurredAtUtc);

    /// <summary>What is wrong with an event, in words, or null when it can be stored.</summary>
    private async Task<string?> CheckAsync(AlagaDbContext db, AttendanceInput input, CancellationToken cancellationToken)
    {
        if (input.EventId == Guid.Empty)
        {
            return "The event has no id.";
        }
        if (input.OccurredAtUtc > time.GetUtcNow() + MaxClockAhead)
        {
            return Words.Of("The event's time is later than now. Check the device's clock.");
        }
        if (input.Note is { Length: > AttendanceEvent.MaxNoteLength })
        {
            return Words.Of("The note is longer than {0} characters.", AttendanceEvent.MaxNoteLength);
        }

        var (child, staff, room, undoes) = input.Kind switch
        {
            AttendanceKind.ChildCheckedIn or AttendanceKind.ChildMoved => (true, false, true, false),
            AttendanceKind.ChildCheckedOut or AttendanceKind.ChildAbsent => (true, false, false, false),
            AttendanceKind.StaffSignedIn => (false, true, true, false),
            AttendanceKind.StaffSignedOut => (false, true, false, false),
            AttendanceKind.Undone => (false, false, false, true),
            _ => throw new ArgumentOutOfRangeException(nameof(input), input.Kind, "Unknown attendance kind."),
        };
        if (child != input.ChildId.HasValue || staff != input.StaffMemberId.HasValue
            || room != input.RoomId.HasValue || undoes != input.UndoesEventId.HasValue)
        {
            return $"{input.Kind} events need {Needs(child, staff, room, undoes)}.";
        }

        if (input.ChildId is { } childId
            && !await db.Children.AnyAsync(c => c.Id == childId && c.CentreId == input.CentreId, cancellationToken))
        {
            return Words.Of("That child isn't at this centre.");
        }
        if (input.StaffMemberId is { } staffId
            && !await db.Staff.AnyAsync(s => s.Id == staffId && s.CentreId == input.CentreId, cancellationToken))
        {
            return Words.Of("That staff member isn't at this centre.");
        }
        if (input.RoomId is { } roomId
            && !await db.Rooms.AnyAsync(r => r.Id == roomId && r.CentreId == input.CentreId, cancellationToken))
        {
            return Words.Of("That room isn't at this centre.");
        }
        if (input.PickedUpBy is { } personId)
        {
            if (input.Kind != AttendanceKind.ChildCheckedOut)
            {
                return Words.Of("Only a check-out names who picked the child up.");
            }
            // The pickup list is checked here too, so no device can release a child to someone
            // who may not pick them up (Milestone 1.2, task 7).
            var link = await db.ChildContacts.AsNoTracking()
                .Where(l => l.ChildId == input.ChildId && l.ContactId == personId)
                .Select(l => new { l.Pickup, Contact = l.Contact.FullName, Child = l.Child.FirstName + " " + l.Child.LastName })
                .SingleOrDefaultAsync(cancellationToken);
            switch (link?.Pickup)
            {
                case null:
                    if (await AttendanceNoticeService.CheckReleaseAsync(
                        db, input.CentreId, input.ChildId!.Value, personId, input.OccurredAtUtc, cancellationToken) is { } notNamed)
                    {
                        return notNamed;
                    }
                    break;
                case PickupPermission.MayNotPickUp:
                    return Words.Of("{0} may not pick up {1}.", link.Contact, link.Child);
                case PickupPermission.NotOnPickupList:
                    return Words.Of("{0} isn't on {1}'s pickup list.", link.Contact, link.Child);
            }
        }
        if (input.LeftFor is { } leftFor)
        {
            if (input.Kind != AttendanceKind.ChildCheckedOut)
            {
                return Words.Of("Only a check-out says where the child went.");
            }
            if (input.PickedUpBy is not null)
            {
                return Words.Of("A child leaves with someone from the pickup list, or for school or on their own, not both.");
            }
            // The parent's permission is checked here too, so no device can let a child go without one
            // (Alberta plan, task 18).
            var who = await db.Children.AsNoTracking()
                .Where(c => c.Id == input.ChildId)
                .Select(c => new { Name = (string.IsNullOrWhiteSpace(c.PreferredName) ? c.FirstName : c.PreferredName) + " " + c.LastName, c.Centre.TimeZoneId })
                .SingleAsync(cancellationToken);
            var said = await LeavingPermissionService.OfChildAsync(db, input.CentreId, input.ChildId!.Value, cancellationToken);
            if (LeavingRules.Refuse(said, leftFor, who.Name, input.OccurredAtUtc, CentreTime.Zone(who.TimeZoneId)) is { } refused)
            {
                return refused;
            }
        }
        if (input.UndoesEventId is { } undoneId)
        {
            var target = await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.Id == undoneId && e.CentreId == input.CentreId)
                .Select(e => (AttendanceKind?)e.Kind)
                .SingleOrDefaultAsync(cancellationToken);
            if (target is null)
            {
                return Words.Of("The event to undo isn't stored at this centre yet.");
            }
            if (target == AttendanceKind.Undone)
            {
                return Words.Of("An undo can't be undone. Record the event again instead.");
            }
        }
        return null;
    }

    private static string Needs(bool child, bool staff, bool room, bool undoes)
    {
        var parts = new List<string>();
        if (child) parts.Add("a child");
        if (staff) parts.Add("a staff member");
        if (room) parts.Add("a room");
        if (undoes) parts.Add("the event it undoes");
        return string.Join(" and ", parts) + ", and nothing else";
    }
}
