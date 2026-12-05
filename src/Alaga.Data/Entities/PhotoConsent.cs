using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A family's answer about sharing photos of their child (Milestone 1.4, task 1): given or
/// declined, who in the family gave it, and who recorded it when. Rows are never changed or
/// deleted; a new answer is a new row, and the latest one stands, so the history is kept. A child
/// with no row has no consent: their photos are never shared.
/// </summary>
/// <remarks>
/// Not an Ontario rule: the product plan's privacy design ("a consent level per child; group photos
/// reach only families of children in them, and never if a pictured child lacks consent").
/// </remarks>
public class PhotoConsent : ITenantOwned
{
    public const int MaxGivenByLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>True when the family agreed to photos being shared with families; false when they declined.</summary>
    public bool IsGiven { get; set; }

    /// <summary>Who in the family answered, and how, for example "Ana Santos, on the enrolment form".</summary>
    public string GivenBy { get; set; } = "";

    public DateTimeOffset RecordedAtUtc { get; set; }

    public Guid? RecordedByUserId { get; set; }
}
