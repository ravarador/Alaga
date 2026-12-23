using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Family;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Identity;

public static class SignInEndpoints
{
    public const string SignInPath = "/signin";
    public const string SignOutPath = "/signout";
    public const string NotAllowedPath = "/app/not-allowed";
    public const string PasskeysPath = "/app/account/passkeys";

    /// <summary>
    /// POST /signout ends the session and goes back to the sign-in page. It takes a form field so
    /// the antiforgery check runs: another site can't sign people out by posting to it. A parent's
    /// notifications stop in this browser too (gaps in the plan, task 4).
    /// </summary>
    public static IEndpointRouteBuilder MapSignOutEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(SignOutPath, async (
            HttpContext context,
            [FromServices] SignInManager<AlagaUser> signInManager,
            [FromServices] FamilyNotificationService notifications,
            [FromServices] ILoggerFactory loggerFactory,
            [FromForm] string? returnUrl) =>
        {
            await signInManager.SignOutAsync();
            if (NotificationCookie.Read(context) is { } thisOne)
            {
                try
                {
                    await notifications.SignedOutAsync(thisOne, context.RequestAborted);
                    NotificationCookie.Forget(context);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // They are signed out all the same. An error page here would leave them signed in.
                    loggerFactory.CreateLogger(typeof(SignInEndpoints)).LogError(e, "The notifications of someone who signed out couldn't be turned off");
                }
            }
            return TypedResults.LocalRedirect($"{SignInPath}?signedOut=true");
        });

        return endpoints;
    }

    /// <summary>
    /// The two calls the passkey script makes before the browser shows its passkey prompt, as in
    /// the .NET 10 Blazor Web App template. Both check the antiforgery token the page gave the script.
    /// POST /passkeys/creation-options: options for making a passkey, for the signed-in person only.
    /// POST /passkeys/request-options: options for signing in with one.
    /// </summary>
    public static IEndpointRouteBuilder MapPasskeyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/passkeys/creation-options", async (
            HttpContext context,
            [FromServices] UserManager<AlagaUser> userManager,
            [FromServices] SignInManager<AlagaUser> signInManager,
            [FromServices] IAntiforgery antiforgery) =>
        {
            await antiforgery.ValidateRequestAsync(context);

            var user = await userManager.GetUserAsync(context.User);
            if (user is null)
            {
                return Results.Unauthorized();
            }

            var optionsJson = await signInManager.MakePasskeyCreationOptionsAsync(new()
            {
                Id = await userManager.GetUserIdAsync(user),
                Name = await userManager.GetUserNameAsync(user) ?? user.DisplayName,
                DisplayName = user.DisplayName,
            });
            return TypedResults.Content(optionsJson, contentType: "application/json");
        }).RequireAuthorization();

        endpoints.MapPost("/passkeys/request-options", async (
            HttpContext context,
            [FromServices] UserManager<AlagaUser> userManager,
            [FromServices] SignInManager<AlagaUser> signInManager,
            [FromServices] IAntiforgery antiforgery,
            [FromQuery] string? username) =>
        {
            await antiforgery.ValidateRequestAsync(context);

            var user = string.IsNullOrEmpty(username) ? null : await userManager.FindByNameAsync(username);
            var optionsJson = await signInManager.MakePasskeyRequestOptionsAsync(user);
            return TypedResults.Content(optionsJson, contentType: "application/json");
        });

        return endpoints;
    }

    /// <summary>
    /// POST /app/organisation/switch moves a person with roles in several organisations to
    /// another one: it remembers the choice on this device, rebuilds their claims (which reads
    /// their roles again) and opens that organisation's home. A form post, so antiforgery applies.
    /// </summary>
    public static IEndpointRouteBuilder MapOrganisationSwitchEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(OrganisationChoice.SwitchPath, async (
            HttpContext context,
            [FromServices] UserManager<AlagaUser> userManager,
            [FromServices] SignInManager<AlagaUser> signInManager,
            [FromServices] MembershipReader membershipReader,
            [FromServices] ILoggerFactory loggerFactory,
            [FromForm] Guid organisationId) =>
        {
            var user = await userManager.GetUserAsync(context.User);
            if (user is null)
            {
                return Results.Challenge();
            }

            var memberships = await membershipReader.ForUserAsync(user.Id, context.RequestAborted);
            if (!memberships.Any(m => m.OrganisationId == organisationId))
            {
                return Results.Forbid();
            }

            OrganisationChoice.Write(context, organisationId);
            await signInManager.RefreshSignInAsync(user);
            loggerFactory.CreateLogger(typeof(OrganisationChoice)).LogInformation("A user switched organisation");
            return Results.LocalRedirect("/app");
        }).RequireAuthorization();

        return endpoints;
    }
}
