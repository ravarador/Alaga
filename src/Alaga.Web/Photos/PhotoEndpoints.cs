using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Photos;

public static class PhotoEndpoints
{
    /// <summary>
    /// GET /app/photos/{token}: the photo a <see cref="PhotoLinks"/> link names, to the person it
    /// was made for (an account, or an unlocked classroom tablet), in the organisation they are signed in to. Anything else is "not found", so
    /// the answer never says whether a photo exists. The browser may keep it for the link's life,
    /// privately, and no shared cache may keep it at all.
    /// </summary>
    public static IEndpointRouteBuilder MapPhotoEndpoint(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(PhotoLinks.PathPrefix + "{token}", async (
            string token,
            HttpContext context,
            [FromServices] PhotoLinks links,
            [FromServices] IPhotoStore store) =>
        {
            if (links.ReadFor(token, context.User) is not { } key)
            {
                return Results.NotFound();
            }
            var photo = await store.ReadAsync(key.OrganisationId, key.PhotoId, context.RequestAborted);
            if (photo is null)
            {
                return Results.NotFound();
            }
            context.Response.Headers.CacheControl = $"private, max-age={(int)PhotoLinks.Lifetime.TotalSeconds}";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File(photo, "image/jpeg");
        }).RequireAuthorization(Alaga.Web.Identity.AppAreas.SignedInOrTabletPolicy);
        return endpoints;
    }
}
