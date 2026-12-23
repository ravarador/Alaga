using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Outings;

/// <summary>An outing's papers as PDFs (gaps in the plan, task 5).</summary>
public static class OutingEndpoints
{
    public static string ListPath(Guid outingId) => $"{OutingService.PathOf(outingId)}/consents.pdf";

    public static string FormsPath(Guid outingId) => $"{OutingService.PathOf(outingId)}/forms.pdf";

    /// <summary>
    /// GET /app/outings/{id}/consents.pdf and /forms.pdf for the centre's managers. Anything else is "not
    /// found". No shared cache may keep them.
    /// </summary>
    public static IEndpointRouteBuilder MapOutingFiles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(OutingService.Path + "/{outingId:guid}/consents.pdf",
                (Guid outingId, HttpContext context, [FromServices] OutingService outings, [FromServices] TimeProvider time) =>
                    FileAsync(outingId, context, outings, o => (OutingPdfMaker.List(o, time.GetUtcNow()), "outing-consents")))
            .RequireAuthorization(AppAreas.OutingsPolicy);
        endpoints.MapGet(OutingService.Path + "/{outingId:guid}/forms.pdf",
                (Guid outingId, HttpContext context, [FromServices] OutingService outings, [FromServices] TimeProvider time) =>
                    FileAsync(outingId, context, outings, o => o.TakesAnswers && o.Awaited > 0
                        ? (OutingPdfMaker.Forms(o, time.GetUtcNow()), "outing-forms")
                        : null))
            .RequireAuthorization(AppAreas.OutingsPolicy);
        return endpoints;
    }

    private static async Task<IResult> FileAsync(Guid outingId, HttpContext context, OutingService outings, Func<OutingView, (byte[] Content, string Name)?> make)
    {
        if (await outings.FindAsync(outingId, context.RequestAborted) is not { } outing || make(outing) is not { } file)
        {
            return Results.NotFound();
        }
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Results.File(file.Content, "application/pdf", $"{file.Name}-{(outing.Plan.Day ?? outing.Today):yyyy-MM-dd}.pdf");
    }
}
