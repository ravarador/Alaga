using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// What a family said about their child's coming or going on a day (away, late, or picked up by someone
/// they name or at another time), or that staff tried to reach them and nobody answered (gaps in the
/// plan, task 2). It is nobody's arrival or departure: those are <see cref="AttendanceEvent"/>s, which
/// always win. Never changed or deleted; one said by mistake, or that no longer holds, is taken back
/// once. What stands on a day is worked out by <see cref="DayNotices"/>, and the rule behind it is on
/// <see cref="AttendanceNoticeRules"/>.
/// </summary>
public class AttendanceNotice : ITenantOwned
{
    /// <summary>Made on the device that sent it.</summary>
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>The centre the child was at when it was said: a notice doesn't follow a child who moves to another one.</summary>
    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public AttendanceNoticeKind Kind { get; set; }

    /// <summary>The day it is about, local to the centre; for an absence, the first one.</summary>
    public DateOnly FirstDay { get; set; }

    /// <summary>For an absence, its last day; otherwise the same day.</summary>
    public DateOnly LastDay { get; set; }

    /// <summary>The local time the child comes, or is picked up, more or less; for nobody answering, when staff tried.</summary>
    public TimeOnly? At { get; set; }

    /// <summary>For an absence, why.</summary>
    public AwayReason? Reason { get; set; }

    /// <summary>Someone who isn't on the pickup list and may pick the child up that day, as the parent said.</summary>
    public string? PersonName { get; set; }

    /// <summary>Who they are to the child, for example "Aunt".</summary>
    public string? PersonRelationship { get; set; }

    public string? PersonPhone { get; set; }

    public string? Note { get; set; }

    /// <summary>Who in the family said it; null when nobody answered.</summary>
    public string? ToldBy { get; set; }

    public HeardBy? Heard { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";

    /// <summary>The account signed in when it was recorded: a guardian takes back only what they said themselves. No foreign key: the notice outlives the account.</summary>
    public Guid? RecordedByUserId { get; set; }

    /// <summary>The classroom tablet it was recorded on, if any.</summary>
    public Guid? TabletId { get; set; }

    /// <summary>On a tablet, the staff member who unlocked it with their PIN.</summary>
    public Guid? RecordedByStaffMemberId { get; set; }

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }

    /// <summary>
    /// The first day it no longer stands: its own first day, or for a child back early from an absence,
    /// the day they are back.
    /// </summary>
    public DateOnly? TakenBackFrom { get; set; }

    public AttendanceNoticeRecord ToRecord() => new(
        Id, ChildId, Kind, FirstDay, LastDay, At, Reason,
        PersonName is null ? null : new NamedPerson(PersonName, PersonRelationship ?? "", PersonPhone), Note, ToldBy, Heard,
        RecordedAtUtc, RecordedByName, TakenBackAtUtc, TakenBackByName, TakenBackFrom);
}
