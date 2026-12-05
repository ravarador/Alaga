using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Incidents;

/// <summary>The signed incident report PDFs (Milestone 1.6, task 2), for the centre's staff and for the child's guardians.</summary>
public static class IncidentEndpoints
{
    /// <summary>
    /// GET /app/incidents/{id}/pdf for staff who see children at the report's centre, and
    /// GET /app/family/{childId}/incidents/{id}/pdf for the child's guardians. Anything else,
    /// and a report not signed yet, is "not found". No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapIncidentPdfs(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/incidents/{incidentId:guid}/pdf", async (Guid incidentId, HttpContext context, [FromServices] IncidentService incidents) =>
            Answer(context, await incidents.PdfAsync(incidentId, context.RequestAborted)))
            .RequireAuthorization();
        endpoints.MapGet("/app/family/{childId:guid}/incidents/{incidentId:guid}/pdf",
            async (Guid childId, Guid incidentId, HttpContext context, [FromServices] IncidentService incidents) =>
                Answer(context, await incidents.FamilyPdfAsync(childId, incidentId, context.RequestAborted)))
            .RequireAuthorization();
        return endpoints;
    }

    private static IResult Answer(HttpContext context, IncidentPdfFile? file)
    {
        if (file is null)
        {
            return Results.NotFound();
        }
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(file.Content, "application/pdf", file.FileName);
    }
}
