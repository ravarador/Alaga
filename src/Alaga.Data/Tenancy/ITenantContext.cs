namespace Alaga.Data.Tenancy;

/// <summary>
/// Supplies the <see cref="TenantScope"/> for each new <see cref="AlagaDbContext"/>. Apps register
/// one: the migration service uses <see cref="TenantScope.System"/>, and the API will use the
/// signed-in user's organisation once sign-in lands (Milestone 0.2).
/// </summary>
public interface ITenantContext
{
    TenantScope Scope { get; }
}

/// <summary>A tenant context that always gives the same scope.</summary>
public sealed class FixedTenantContext(TenantScope scope) : ITenantContext
{
    public TenantScope Scope { get; } = scope ?? throw new ArgumentNullException(nameof(scope));
}
