using Alaga.Web.Components.Tablet;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Alaga.Web.Tablets;

/// <summary>Where the tablet's page for parents asks for the next code (wwwroot/js/tablet-door.js).</summary>
public static class TabletDoorEndpoints
{
    public const string CodePath = TabletAuthentication.DoorPath + "/code";

    /// <summary>
    /// GET /tablet/door/code, with the tablet's device credential: the part of its page that holds the
    /// code (<see cref="TabletDoorPart"/>), as it is now. A device that isn't a tablet gets "not found".
    /// </summary>
    public static IEndpointRouteBuilder MapTabletDoor(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(CodePath, async Task<IResult> (HttpContext context, TabletService tablets, TimeProvider time) =>
        {
            context.Response.Headers.CacheControl = "private, no-store";
            return await tablets.IdentifyAsync(TabletAuthentication.ReadDeviceCredential(context), context.RequestAborted) is { } tablet
                ? new RazorComponentResult<TabletDoorPart>(new { Code = DoorDrawing.For(tablet, time.GetUtcNow(), DoorDrawing.SiteOf(context.Request)) })
                : TypedResults.NotFound();
        });
        return endpoints;
    }
}
