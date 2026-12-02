using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Alaga.Web.Identity;

/// <summary>Claims Alaga adds to a signed-in person's cookie, on top of Identity's own.</summary>
public static class AlagaClaims
{
    /// <summary>The name shown in the app, for example "Demo Director".</summary>
    public const string DisplayName = "alaga:display_name";

    /// <summary>The organisation the person is working in now. Every database query is limited to it.</summary>
    public const string OrganisationId = "alaga:organisation_id";

    /// <summary>The name of <see cref="OrganisationId"/>, for menus.</summary>
    public const string OrganisationName = "alaga:organisation_name";

    /// <summary>
    /// One claim per role in the current organisation: the role's name, then a colon and the
    /// centre id for a role over one centre, for example "Director:0a1a…" or "Owner".
    /// </summary>
    public const string Role = "alaga:role";

    /// <summary>The signed-in person's display name, falling back to their email.</summary>
    public static string DisplayNameOf(ClaimsPrincipal user) =>
        user.FindFirstValue(DisplayName) ?? user.Identity?.Name ?? "";

    /// <summary>The organisation the person is signed in to, or null if they hold no role anywhere.</summary>
    public static Guid? OrganisationIdOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
            && Guid.TryParse(user.FindFirstValue(OrganisationId), out var id)
            && id != Guid.Empty
                ? id
                : null;

    /// <summary>The signed-in person's account id, or null when signed out.</summary>
    public static Guid? UserIdOf(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
            && Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
                ? id
                : null;

    /// <summary>The person's roles in the current organisation, read back from their <see cref="Role"/> claims.</summary>
    public static IReadOnlyList<(Role Role, Guid? CentreId)> RolesOf(ClaimsPrincipal user)
    {
        var roles = new List<(Role, Guid?)>();
        foreach (var claim in user.FindAll(Role))
        {
            if (TryParseRole(claim.Value, out var role, out var centreId))
            {
                roles.Add((role, centreId));
            }
        }
        return roles;
    }

    /// <summary>The <see cref="Role"/> claim value for one role.</summary>
    public static string RoleValue(Role role, Guid? centreId) =>
        centreId is { } id ? $"{role}:{id.ToString("D", CultureInfo.InvariantCulture)}" : role.ToString();

    private static bool TryParseRole(string value, out Role role, out Guid? centreId)
    {
        centreId = null;
        var parts = value.Split(':', 2);
        if (!Enum.TryParse(parts[0], ignoreCase: false, out role) || !Enum.IsDefined(role))
        {
            return false;
        }
        if (parts.Length == 1)
        {
            return true;
        }
        if (Guid.TryParse(parts[1], out var id))
        {
            centreId = id;
            return true;
        }
        return false;
    }

    /// <summary>
    /// The organisation a person works in after signing in. With roles in several organisations
    /// it is the first by name, until they choose another (Milestone 0.2, task 9).
    /// </summary>
    public static Guid? DefaultOrganisation(IReadOnlyList<Membership> memberships) =>
        memberships.Count == 0 ? null : memberships[0].OrganisationId;
}

/// <summary>Builds the signed-in person's claims when they sign in.</summary>
public class AlagaClaimsPrincipalFactory(
    UserManager<AlagaUser> userManager,
    IOptions<IdentityOptions> options,
    MembershipReader membershipReader)
    : UserClaimsPrincipalFactory<AlagaUser>(userManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AlagaUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AlagaClaims.DisplayName, user.DisplayName));

        var memberships = await membershipReader.ForUserAsync(user.Id);
        if (AlagaClaims.DefaultOrganisation(memberships) is { } organisationId)
        {
            var inOrganisation = memberships.Where(m => m.OrganisationId == organisationId).ToList();
            identity.AddClaim(new Claim(AlagaClaims.OrganisationId, organisationId.ToString("D", CultureInfo.InvariantCulture)));
            identity.AddClaim(new Claim(AlagaClaims.OrganisationName, inOrganisation[0].OrganisationName));
            foreach (var membership in inOrganisation)
            {
                identity.AddClaim(new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(membership.Role, membership.CentreId)));
            }
        }

        return identity;
    }
}
