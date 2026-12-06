using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A director's correction to a staff member's time clock (Milestone 3.4, task 6), kept beside the
/// punches rather than changing them: either a punch that was missed (its kind and time) or a
/// punch that shouldn't count (the id of the punch, or of an earlier correction's punch, it voids).
/// Moving a punch is voiding it and adding the right one. Each says why. A past event, so its
/// times are UTC. Rows are never changed or deleted.
/// </summary>
public class TimePunchCorrection : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxReasonLength = 500;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid StaffMemberId { get; set; }

    /// <summary>The punch this voids: a <see cref="TimePunch"/>, or a punch an earlier correction added. Null for an added punch.</summary>
    public Guid? VoidsPunchId { get; set; }

    /// <summary>The kind of punch added; null for a void.</summary>
    public TimePunchKind? Kind { get; set; }

    /// <summary>When the added punch happened; null for a void.</summary>
    public DateTimeOffset? AtUtc { get; set; }

    public required string Reason { get; set; }

    public DateTimeOffset CorrectedAtUtc { get; set; }

    public required string CorrectedByName { get; set; }
}
