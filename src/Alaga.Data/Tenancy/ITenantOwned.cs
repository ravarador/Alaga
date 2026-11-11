namespace Alaga.Data.Tenancy;

/// <summary>
/// A row that belongs to one organisation. Every entity with an OrganisationId implements it,
/// which gives it the tenant query filter, the save check and the row-level security policy.
/// A unit test fails if an entity has an OrganisationId but not this interface.
/// </summary>
public interface ITenantOwned
{
    Guid OrganisationId { get; }
}
