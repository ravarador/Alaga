using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// One change to one row: who made it, when, and what changed. Written automatically by
/// <see cref="AlagaDbContext"/> in the same transaction as the change. Append-only: the
/// database refuses to update or delete an entry, even for the system scope.
/// </summary>
public class AuditEntry : ITenantOwned
{
    public long Id { get; set; }

    /// <summary>The organisation whose row changed. Each organisation sees only its own log.</summary>
    public Guid OrganisationId { get; set; }

    public DateTimeOffset OccurredAtUtc { get; set; }

    /// <summary>The signed-in user who made the change, or null for the system.</summary>
    public Guid? ActorUserId { get; set; }

    /// <summary>The name of who made the change at the time, kept even if the account is later renamed or removed.</summary>
    public required string ActorName { get; set; }

    public AuditAction Action { get; set; }

    /// <summary>The kind of row that changed, for example "Room".</summary>
    public required string EntityType { get; set; }

    /// <summary>The changed row's id.</summary>
    public required string EntityId { get; set; }

    /// <summary>
    /// The values as JSON, by property name. Added: <c>{"Name": {"new": "Toddler 2"}}</c>;
    /// changed: <c>{"LicensedCapacity": {"old": 12, "new": 20}}</c>, only the properties that
    /// changed; deleted: <c>{"Name": {"old": "Toddler 2"}}</c>.
    /// </summary>
    public required string Changes { get; set; }
}

public enum AuditAction
{
    Added,
    Modified,
    Deleted,
}
