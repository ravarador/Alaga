using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A centre's menu for one month, published to its families (Milestone 2.6, task 1). Until a
/// month is published, families don't see its menu; once it is, they see the menu as it stands,
/// changes included (each change to a meal is in the audit log). A month is published once, and
/// the row is never changed or deleted.
/// </summary>
public class MenuPublication : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The first day of the month, in the centre's own calendar.</summary>
    public DateOnly Month { get; set; }

    public DateTimeOffset PublishedAtUtc { get; set; }

    public required string PublishedByName { get; set; }
}
