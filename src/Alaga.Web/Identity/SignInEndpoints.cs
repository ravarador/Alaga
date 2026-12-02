using Alaga.Data.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Identity;

public static class SignInEndpoints
{
    public const string SignInPath = "/signin";
    public const string SignOutPath = "/signout";
    public const string NotAllowedPath = "/app/not-allowed";

    /// <summary>
    /// POST /signout ends the session and goes back to the sign-in page. It takes a form field so
    /// the antiforgery check runs: another site can't sign people out by posting to it.
    /// </summary>
    public static IEndpointRouteBuilder MapSignOutEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(SignOutPath, async (SignInManager<AlagaUser> signInManager, [FromForm] string? returnUrl) =>
        {
            await signInManager.SignOutAsync();
            return TypedResults.LocalRedirect($"{SignInPath}?signedOut=true");
        });

        return endpoints;
    }
}
