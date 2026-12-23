using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.IndividualPlans;

/// <summary>A child's individualized plan as a PDF (gaps in the plan, task 6).</summary>
public static class IndividualPlanEndpoints
{
    public static string PdfPath(Guid childId) => $"{IndividualPlanService.PathOf(childId)}.pdf";

    /// <summary>
    /// GET /app/children/{id}/plan.pdf, the plan that holds now, for staff who may see the child. Anything
    /// else is "not found". No shared cache may keep it.
    /// </summary>
    public static IEndpointRouteBuilder MapIndividualPlanFiles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/children/{childId:guid}/plan.pdf",
                async (Guid childId, HttpContext context, [FromServices] IndividualPlanService plans, [FromServices] TimeProvider time) =>
                {
                    if (await plans.FindAsync(childId, context.RequestAborted) is not { Current: { } plan } child)
                    {
                        return Results.NotFound();
                    }
                    context.Response.Headers.CacheControl = "private, no-store";
                    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                    return Results.File(IndividualPlanPdfMaker.Make(child, plan, time.GetUtcNow()), "application/pdf", $"individualized-plan-{child.Today:yyyy-MM-dd}.pdf");
                })
            .RequireAuthorization(AppAreas.ChildrenPolicy);
        return endpoints;
    }
}
