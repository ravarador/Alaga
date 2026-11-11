using System.Security.Claims;
using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Alaga.Web.Identity;

/// <summary>Claims Alaga adds to a signed-in person's cookie, on top of Identity's own.</summary>
public static class AlagaClaims
{
    /// <summary>The name shown in the app, for example "Demo Director".</summary>
    public const string DisplayName = "alaga:display_name";

    /// <summary>The signed-in person's display name, falling back to their email.</summary>
    public static string DisplayNameOf(ClaimsPrincipal user) =>
        user.FindFirstValue(DisplayName) ?? user.Identity?.Name ?? "";
}

/// <summary>Builds the signed-in person's claims when they sign in.</summary>
public class AlagaClaimsPrincipalFactory(UserManager<AlagaUser> userManager, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AlagaUser>(userManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AlagaUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(AlagaClaims.DisplayName, user.DisplayName));
        return identity;
    }
}
