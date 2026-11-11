namespace Alaga.Data.Tenancy;

/// <summary>
/// Which organisation's data a database context may see and change. Every context has exactly
/// one scope, fixed when it is created:
/// <list type="bullet">
/// <item><see cref="ForOrganisation"/>: one organisation (tenant), the normal case for a signed-in user.</item>
/// <item><see cref="System"/>: every organisation, for the migration service and other platform jobs.</item>
/// <item><see cref="None"/>: no organisation. Sees no tenant data and can't change any. The default,
/// so a context that was never given a scope fails closed.</item>
/// </list>
/// </summary>
public sealed record TenantScope
{
    private TenantScope(Guid? organisationId, bool isSystem)
    {
        OrganisationId = organisationId;
        IsSystem = isSystem;
    }

    /// <summary>The organisation this scope is limited to, or null for <see cref="System"/> and <see cref="None"/>.</summary>
    public Guid? OrganisationId { get; }

    /// <summary>True when the scope covers every organisation.</summary>
    public bool IsSystem { get; }

    public static TenantScope None { get; } = new(null, false);

    public static TenantScope System { get; } = new(null, true);

    public static TenantScope ForOrganisation(Guid organisationId) =>
        organisationId == Guid.Empty
            ? throw new ArgumentException("An organisation id can't be empty.", nameof(organisationId))
            : new TenantScope(organisationId, false);

    /// <summary>True when this scope may see and change rows of <paramref name="organisationId"/>.</summary>
    public bool Allows(Guid organisationId) => IsSystem || OrganisationId == organisationId;

    public override string ToString() =>
        IsSystem ? "system" : OrganisationId is { } id ? $"organisation {id}" : "none";
}
