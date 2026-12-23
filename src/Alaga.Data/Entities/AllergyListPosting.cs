using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// That a centre put up its list of allergies and food restrictions, or took it down because no child is on
/// it any more (gaps in the plan, task 10). The last one tells whether the list on the wall is still right,
/// and they all show an inspector when it was replaced, so a row is never changed or deleted.
/// </summary>
/// <remarks>It doesn't keep what was on the list: that is the children's health, which their own records hold.</remarks>
public class AllergyListPosting : ITenantOwned
{
    public const int MaxNameLength = 200;

    /// <summary>A SHA-256 hash in hexadecimal.</summary>
    public const int FingerprintLength = 64;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public DateTimeOffset PostedAtUtc { get; set; }

    public required string PostedByName { get; set; }

    /// <summary>How many children were on it; none when it was taken down.</summary>
    public int Children { get; set; }

    /// <summary>What the list said, as a code that only tells whether another list says the same.</summary>
    public required string Fingerprint { get; set; }
}
