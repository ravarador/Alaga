using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Alaga.Web.Safety;

/// <summary>The Safety pages' PDFs: a serious occurrence's posting notice, the yearly analysis, and Alberta's emergency sheets.</summary>
public static class SafetyEndpoints
{
    /// <summary>The emergency sheet's "room" for children with no room yet.</summary>
    public const string NoRoom = "none";

    /// <summary>The link to a room's emergency sheet, or to every room's.</summary>
    public static string EmergencyRecordsUrl(Guid centreId, EmergencySheet? room = null) =>
        $"/app/safety/emergency-records/{centreId}.pdf" + (room is null ? "" : $"?room={room.RoomId?.ToString() ?? NoRoom}");

    /// <summary>
    /// GET /app/safety/occurrences/{id}/notice.pdf for the centre's managers. Anything else, and an
    /// occurrence with no notice prepared, is "not found". No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapSafetyFiles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/safety/occurrences/{occurrenceId:guid}/notice.pdf",
            async (Guid occurrenceId, HttpContext context, [FromServices] SeriousOccurrenceService occurrences) =>
            {
                var file = await occurrences.NoticePdfAsync(occurrenceId, context.RequestAborted);
                if (file is null)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return Results.File(file.Content, "application/pdf", file.FileName);
            })
            .RequireAuthorization(AppAreas.SafetyPolicy);
        // Milestone 3.5, task 6: the yearly analysis for the program adviser.
        endpoints.MapGet("/app/safety/analysis/{centreId:guid}/{year:int}/analysis.pdf",
            async (Guid centreId, int year, HttpContext context, [FromServices] OccurrenceAnalysisService analyses) =>
            {
                var file = await analyses.PdfAsync(centreId, year, context.RequestAborted);
                if (file is null)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return Results.File(file.Content, "application/pdf", file.FileName);
            })
            .RequireAuthorization(AppAreas.SafetyPolicy);
        // Alberta plan, task 8: the emergency sheets, for one room (?room=its id, or "none" for children
        // with no room yet) or, without it, every room.
        endpoints.MapGet("/app/safety/emergency-records/{centreId:guid}.pdf",
            async (Guid centreId, string? room, HttpContext context, [FromServices] EmergencyRecordService records) =>
            {
                EmergencySheet? sheet = null;
                if (room is not null)
                {
                    if (room == NoRoom)
                    {
                        sheet = new EmergencySheet(null);
                    }
                    else if (Guid.TryParse(room, out var roomId))
                    {
                        sheet = new EmergencySheet(roomId);
                    }
                    else
                    {
                        return Results.NotFound();
                    }
                }
                var file = await records.PdfAsync(centreId, sheet, context.RequestAborted);
                if (file is null)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                // Shown in the browser, to print from there; the name is for saving it.
                var disposition = new ContentDispositionHeaderValue("inline");
                disposition.SetHttpFileName(file.FileName);
                context.Response.Headers.ContentDisposition = disposition.ToString();
                return Results.File(file.Content, "application/pdf");
            })
            .RequireAuthorization(AppAreas.SafetyPolicy);
        return endpoints;
    }
}
