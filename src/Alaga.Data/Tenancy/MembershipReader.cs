using Alaga.Data.Auditing;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Data.Tenancy;

/// <summary>One role a person holds: in which organisation, and over the whole of it or one centre.</summary>
/// <param name="CentreId">The one centre the role covers, or null for the whole organisation.</param>
public sealed record Membership(
    Guid OrganisationId,
    string OrganisationName,
    Role Role,
    Guid? CentreId,
    string? CentreName);

/// <summary>
/// Reads the organisations and roles of one person at sign-in, before any organisation is chosen.
/// </summary>
/// <remarks>
/// Role assignments are tenant-owned, so a context scoped to no organisation can't see them, and
/// a context scoped to one can't see the person's roles elsewhere. This reader therefore opens its
/// own short-lived context with <see cref="TenantScope.System"/>, and the only query it runs is
/// limited to the one person's own assignments. Nothing else should use a system scope in the apps.
/// </remarks>
public sealed class MembershipReader(DbContextOptions<AlagaDbContext> options)
{
    /// <summary>Every role <paramref name="userId"/> holds, ordered by organisation name.</summary>
    public async Task<IReadOnlyList<Membership>> ForUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var db = new AlagaDbContext(
            options, new FixedTenantContext(TenantScope.System), FixedAuditActor.System);

        var rows = await db.RoleAssignments
            .AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => new Membership(
                r.OrganisationId,
                r.Organisation.Name,
                r.Role,
                r.CentreId,
                r.Centre == null ? null : r.Centre.Name))
            .ToListAsync(cancellationToken);

        return rows
            .OrderBy(m => m.OrganisationName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.OrganisationId)
            .ThenBy(m => m.Role)
            .ThenBy(m => m.CentreName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}
