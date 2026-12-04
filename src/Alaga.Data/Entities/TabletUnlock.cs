using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// One try at unlocking a classroom tablet with a staff PIN, or a director clearing a lockout
/// (Milestone 1.2, task 4). Kept as events, never changed, so the lockout is worked out from
/// them and each try is in the audit log (docs/design/phase-1-spike.md, section 5, point 5).
/// </summary>
public class TabletUnlock : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid TabletId { get; set; }

    public Guid StaffMemberId { get; set; }

    public TabletUnlockOutcome Outcome { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>For <see cref="TabletUnlockOutcome.Cleared"/>, the director who cleared the lockout.</summary>
    public Guid? ClearedByUserId { get; set; }
}

/// <summary>Stored by name.</summary>
public enum TabletUnlockOutcome
{
    /// <summary>The PIN was right: the tablet unlocked for this person.</summary>
    Unlocked,

    /// <summary>The PIN was wrong.</summary>
    WrongPin,

    /// <summary>A try while the person was locked out on this tablet. It isn't checked and doesn't count.</summary>
    WhileLockedOut,

    /// <summary>A director cleared the person's lockout on this tablet.</summary>
    Cleared,
}
