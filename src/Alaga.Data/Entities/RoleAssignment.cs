using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// Gives a user one role over a scope. The scope is always an organisation, and optionally one
/// centre in it: with no centre, the role covers the whole organisation. Room scope arrives with
/// rooms in Milestone 0.3. The database refuses a centre that belongs to another organisation.
/// </summary>
public class RoleAssignment : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public AlagaUser User { get; set; } = null!;

    public Role Role { get; set; }

    /// <summary>The organisation (tenant) this role applies in.</summary>
    public Guid OrganisationId { get; set; }

    public Organisation Organisation { get; set; } = null!;

    /// <summary>The one centre this role applies to, or null for the whole organisation.</summary>
    public Guid? CentreId { get; set; }

    public Centre? Centre { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}
