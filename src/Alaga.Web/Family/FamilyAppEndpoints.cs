using Alaga.Web.Identity;

namespace Alaga.Web.Family;

/// <summary>
/// The family pages as a web app on a phone's home screen (Milestone 1.5, task 4). The manifest
/// (wwwroot/app.webmanifest) names the app, its icons and where it opens: <see cref="StartPath"/>.
/// Chromium browsers install a site whose manifest has a name, a 192px and a 512px icon, a start
/// URL and a display mode, served over HTTPS; a service worker isn't needed (MDN, "Making PWAs
/// installable"). iPhones use the apple-touch-icon the page links to.
/// </summary>
public static class FamilyAppEndpoints
{
    /// <summary>Where the app opens: a parent's My children, anyone else's Today page.</summary>
    public const string StartPath = "/app/start";

    /// <summary>The manifest's address. Linked from every page but the classroom tablet's.</summary>
    public const string ManifestPath = "/app.webmanifest";

    /// <summary>
    /// GET /app/start sends a signed-in parent to My children, and staff to Today. Someone signed
    /// out goes to the sign-in page first, and comes back here after.
    /// </summary>
    public static IEndpointRouteBuilder MapFamilyAppStart(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(StartPath, (HttpContext context) => TypedResults.LocalRedirect(StartFor(context.User)))
            .RequireAuthorization();
        return endpoints;
    }

    /// <summary>My children for someone whose only role with children is parent; Today for everyone else.</summary>
    public static string StartFor(System.Security.Claims.ClaimsPrincipal user) =>
        AppAreas.Children.PathFor(user) == AppAreas.FamilyPath ? AppAreas.FamilyPath : AppAreas.Home.Path;
}
