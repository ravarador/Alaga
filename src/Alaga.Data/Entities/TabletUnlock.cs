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

    /// <summary>
    /// Made in the app with no connection, checked against the PINs kept on the tablet, and sent
    /// when it reconnected (Milestone 1.7, task 5). <see cref="OccurredAtUtc"/> is then the
    /// tablet's clock. The server doesn't let an offline unlock end a run of wrong PINs
    /// (<see cref="Alaga.Ratios.PinRules.LockedUntil"/>).
    /// </summary>
    public bool Offline { get; set; }

    /// <summary>For <see cref="TabletUnlockOutcome.Cleared"/>, the director who cleared the lockout.</summary>
    public Guid? ClearedByUserId { get; set; }
}
