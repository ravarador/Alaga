using System.Security.Claims;
using Alaga.Data.Entities;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Alaga.Web.Identity;

/// <summary>
/// Checks every minute that the person behind an open page is still allowed in. If their
/// account was changed in a way that ends sessions (Identity's security stamp), or the support
/// session they work in has ended (Milestone 4.5, task 1), the page signs them out instead of
/// carrying on with the old sign-in. A classroom tablet's session is checked against its tablet
/// and staff member instead.
/// </summary>
public sealed class IdentityRevalidatingAuthenticationStateProvider(
    ILoggerFactory loggerFactory,
    IServiceScopeFactory scopeFactory,
    IOptions<IdentityOptions> options)
    : RevalidatingServerAuthenticationStateProvider(loggerFactory)
{
    // Every minute, not every 30, so an open page leaves a support session within a minute of its end.
    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(1);

    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        if (Tablets.TabletClaims.IsTablet(authenticationState.User))
        {
            // A classroom tablet's session: the tablet not revoked, and the staff member still there with a PIN.
            return await scope.ServiceProvider.GetRequiredService<Tablets.TabletService>()
                .IsSessionValidAsync(authenticationState.User, cancellationToken);
        }
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AlagaUser>>();
        if (!await Support.SupportSessionCheck.IsStillOpenAsync(scope.ServiceProvider, authenticationState.User, cancellationToken))
        {
            return false;
        }
        return await ValidateSecurityStampAsync(userManager, authenticationState.User);
    }

    private async Task<bool> ValidateSecurityStampAsync(UserManager<AlagaUser> userManager, ClaimsPrincipal principal)
    {
        var user = await userManager.GetUserAsync(principal);
        if (user is null)
        {
            return false;
        }

        if (!userManager.SupportsUserSecurityStamp)
        {
            return true;
        }

        var principalStamp = principal.FindFirstValue(options.Value.ClaimsIdentity.SecurityStampClaimType);
        var userStamp = await userManager.GetSecurityStampAsync(user);
        return principalStamp == userStamp;
    }
}
