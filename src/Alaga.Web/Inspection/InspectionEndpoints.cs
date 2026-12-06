using System.Globalization;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Inspection;

/// <summary>A room's records pack as a PDF (Milestone 3.6, task 3).</summary>
public static class InspectionEndpoints
{
    /// <summary>
    /// GET /app/inspection/rooms/{roomId}/pack.pdf?from=2026-11-01&amp;to=2026-11-30 for the centre's
    /// managers. Anything else, or a period that isn't allowed, is "not found". No shared cache may
    /// keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapInspectionFiles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/inspection/rooms/{roomId:guid}/pack.pdf",
            async (Guid roomId, string? from, string? to, HttpContext context, [FromServices] RoomPackService packs) =>
            {
                if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
                    || !DateOnly.TryParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last))
                {
                    return Results.NotFound();
                }
                var file = await packs.PdfAsync(roomId, first, last, context.RequestAborted);
                if (file is null)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return Results.File(file.Content, "application/pdf", file.FileName);
            })
            .RequireAuthorization(AppAreas.InspectionPolicy);
        return endpoints;
    }
}
