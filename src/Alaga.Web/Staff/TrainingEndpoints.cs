using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Staff;

/// <summary>A centre's staff training record as a PDF (gaps in the plan, task 1).</summary>
public static class TrainingEndpoints
{
    /// <summary>
    /// GET /app/staff/training/{centreId}.pdf for the centre's managers. Anything else is "not found".
    /// No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapTrainingFiles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(TrainingService.Path + "/{centreId:guid}.pdf",
            async (Guid centreId, HttpContext context, [FromServices] TrainingService training) =>
            {
                var file = await training.PdfAsync(centreId, context.RequestAborted);
                if (file is null)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                return Results.File(file.Content, "application/pdf", file.FileName);
            })
            .RequireAuthorization(AppAreas.StaffPolicy);
        return endpoints;
    }
}
