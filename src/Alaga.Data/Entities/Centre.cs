namespace Alaga.Data.Entities;

/// <summary>
/// One licensed childcare centre belonging to an organisation.
/// Milestone 0.2 keeps only its name; Milestone 0.3 adds its address, licence and rooms.
/// </summary>
public class Centre
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Organisation Organisation { get; set; } = null!;

    public required string Name { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}
