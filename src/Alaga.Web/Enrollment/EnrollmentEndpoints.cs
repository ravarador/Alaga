using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Enrollment;

/// <summary>The signed enrollment forms as PDFs (Milestone 2.5, task 4), for the centre's managers and for the family.</summary>
public static class EnrollmentEndpoints
{
    /// <summary>
    /// GET /app/enrollment/forms/{id}/pdf for the centre's managers, and
    /// GET /app/family/enrollment/{id}/pdf for the family whose forms they are. Anything else, and
    /// forms not signed yet, is "not found". No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapEnrollmentPdfs(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/enrollment/forms/{formId:guid}/pdf", async (Guid formId, HttpContext context, [FromServices] EnrollmentFormService forms) =>
            Answer(context, await forms.CentrePdfAsync(formId, context.RequestAborted)))
            .RequireAuthorization();
        endpoints.MapGet("/app/family/enrollment/{formId:guid}/pdf", async (Guid formId, HttpContext context, [FromServices] EnrollmentFormService forms) =>
            Answer(context, await forms.FamilyPdfAsync(formId, context.RequestAborted)))
            .RequireAuthorization();
        return endpoints;
    }

    private static IResult Answer(HttpContext context, EnrollmentPdfFile? file)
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
