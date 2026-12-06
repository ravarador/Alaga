using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Alaga.Web.Documents;

/// <summary>The parent handbook and program statement PDFs (Milestone 2.6, task 2).</summary>
public static class DocumentEndpoints
{
    /// <summary>The address of a document's PDF.</summary>
    public static string PdfPath(Guid documentId) => $"/app/documents/{documentId}/pdf";

    /// <summary>
    /// GET /app/documents/{id}/pdf for the centre's managers and staff, and for the families of
    /// children at the centre. Anyone else gets "not found". No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapDocumentPdfs(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/documents/{documentId:guid}/pdf", async (Guid documentId, HttpContext context, [FromServices] DocumentService documents) =>
            {
                var file = await documents.FileAsync(documentId, context.RequestAborted);
                if (file is null)
                {
                    return Results.NotFound();
                }
                context.Response.Headers.CacheControl = "private, no-store";
                context.Response.Headers["X-Content-Type-Options"] = "nosniff";
                // Inline, so the family reads it in the browser before signing; the name is kept for saving.
                var disposition = new ContentDispositionHeaderValue("inline");
                disposition.SetHttpFileName(file.FileName);
                context.Response.Headers.ContentDisposition = disposition.ToString();
                return Results.File(file.Content, "application/pdf");
            })
            .RequireAuthorization();
        return endpoints;
    }
}
