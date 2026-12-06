using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Identity;
using Alaga.Web.Tablets;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Support;

/// <summary>
/// Keeps a support person out of a customer's centre once their session has ended or run out
/// (Milestone 4.5, task 1): each request checks the session in their sign-in is still open, and
/// if it isn't, rebuilds their sign-in without it, so they are back in the support console.
/// </summary>
public static class SupportSessionCheck
{
    /// <summary>False when <paramref name="user"/> works in a support session that is no longer open.</summary>
    public static async Task<bool> IsStillOpenAsync(IServiceProvider services, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        if (SupportClaims.SessionIdOf(user) is not { } sessionId)
        {
            return true;
        }
        return AlagaClaims.UserIdOf(user) is { } userId
            && await services.GetRequiredService<SupportReader>()
                .IsOpenAsync(sessionId, userId, services.GetRequiredService<TimeProvider>().GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Runs after Identity's own check of the sign-in cookie (<paramref name="inner"/>): a cookie
    /// from an ended session is replaced by one without it.
    /// </summary>
    public static Func<CookieValidatePrincipalContext, Task> After(Func<CookieValidatePrincipalContext, Task> inner) => async context =>
    {
        await inner(context);
        if (context.Principal is not { } principal
            || await IsStillOpenAsync(context.HttpContext.RequestServices, principal, context.HttpContext.RequestAborted))
        {
            return;
        }
        var services = context.HttpContext.RequestServices;
        var user = await services.GetRequiredService<UserManager<AlagaUser>>().GetUserAsync(principal);
        if (user is null)
        {
            context.RejectPrincipal();
            return;
        }
        context.ReplacePrincipal(await services.GetRequiredService<SignInManager<AlagaUser>>().CreateUserPrincipalAsync(user));
        context.ShouldRenew = true;
    };

    /// <summary>The support console's policy: support staff, signed in to their own account (not a tablet).</summary>
    public static AuthorizationBuilder AddSupportPolicy(this AuthorizationBuilder builder) =>
        builder.AddPolicy(SupportClaims.Policy, policy => policy
            .RequireAuthenticatedUser()
            .RequireAssertion(context => !TabletClaims.IsTablet(context.User) && SupportClaims.IsStaff(context.User)));

    /// <summary>
    /// POST /app/support/end ends the support person's open session, rebuilds their sign-in
    /// without it, and returns them to the console. A form post, so antiforgery applies.
    /// </summary>
    public static IEndpointRouteBuilder MapSupportEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(SupportClaims.EndPath, async (
            HttpContext context,
            [FromServices] SupportService support,
            [FromServices] UserManager<AlagaUser> userManager,
            [FromServices] SignInManager<AlagaUser> signInManager) =>
        {
            var user = await userManager.GetUserAsync(context.User);
            if (user is null)
            {
                return Results.Challenge();
            }
            await support.EndAsync(context.User, context.RequestAborted);
            await signInManager.RefreshSignInAsync(user);
            return Results.LocalRedirect(SupportClaims.ConsolePath + "?done=ended");
        }).RequireAuthorization(SupportClaims.Policy);

        return endpoints;
    }
}
