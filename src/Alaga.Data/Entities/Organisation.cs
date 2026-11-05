namespace Alaga.Data.Entities;

/// <summary>
/// A customer of Alaga: the business that runs one or more centres (the tenant).
/// Milestone 0.2 keeps only its name; Milestone 0.3 adds the rest of its settings.
/// </summary>
public class Organisation
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<Centre> Centres { get; } = [];
}
