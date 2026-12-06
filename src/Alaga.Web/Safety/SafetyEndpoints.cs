using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Safety;

/// <summary>The serious occurrence posting notice as a PDF (Milestone 3.5, task 2).</summary>
public static class SafetyEndpoints
{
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
        return endpoints;
    }
}
