using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// One licensed childcare centre belonging to an organisation. Its province picks the rule pack
/// that sets its rooms' ratios. Later Milestone 0.3 tasks add its address and licence.
/// </summary>
public class Centre : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Organisation Organisation { get; set; } = null!;

    public required string Name { get; set; }

    /// <summary>The two-letter province code whose rules apply, for example "ON".</summary>
    public string Province { get; set; } = Provinces.Ontario;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<Room> Rooms { get; } = [];
}
