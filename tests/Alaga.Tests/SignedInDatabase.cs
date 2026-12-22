using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Auditing;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Alaga.Tests;

/// <summary>
/// The context factory the web app gives a service for a signed-in person: scoped to their
/// organisation and audited as them, as SignedInTenantContext and SignedInAuditActor do. Lets a
/// test call a web service against the real database without a browser.
/// </summary>
public sealed class SignedInDatabase(AspireAppFixture fixture, ClaimsPrincipal user, IInterceptor? interceptor = null) : IDbContextFactory<AlagaDbContext>
{
    public AlagaDbContext CreateDbContext() => CreateDbContextAsync().GetAwaiter().GetResult();

    public Task<AlagaDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
    {
        var scope = AlagaClaims.OrganisationIdOf(user) is { } id ? TenantScope.ForOrganisation(id) : TenantScope.None;
        return fixture.OpenDatabaseAsync(scope, new SignedInAuditActor(new CurrentUser { User = user }), interceptor: interceptor);
    }

    /// <summary>A signed-in person with one role in an organisation.</summary>
    public static ClaimsPrincipal Person(Guid organisationId, Alaga.Data.Entities.Role role, Guid? centreId, string? name = null) => new(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new Claim(AlagaClaims.DisplayName, name ?? $"Test {role}"),
            new Claim(AlagaClaims.OrganisationId, organisationId.ToString()),
            new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(role, centreId)),
        ],
        authenticationType: "Test"));
}
