using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Alaga.Web.Billing;

/// <summary>The billing pages' PDFs (Alberta plan, task 14): an invoice, and a month's invoices to print.</summary>
public static class BillingEndpoints
{
    /// <summary>The link to an invoice's PDF.</summary>
    public static string InvoiceUrl(Guid invoiceId) => $"/app/billing/invoices/{invoiceId}.pdf";

    /// <summary>The link to the PDF of a month's invoices that nobody got by email.</summary>
    public static string ToPrintUrl(Guid centreId, DateOnly month) => $"/app/billing/invoices/to-print/{centreId}/{BillingCalendar.Text(month)}.pdf";

    /// <summary>
    /// GET <see cref="InvoiceUrl"/> and <see cref="ToPrintUrl"/>, for whoever bills the centre's families.
    /// Anything else is "not found". No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapBillingFiles(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/billing/invoices/{invoiceId:guid}.pdf",
            async (Guid invoiceId, HttpContext context, [FromServices] InvoiceService invoices) =>
                Pdf(await invoices.PdfAsync(invoiceId, context.RequestAborted), context))
            .RequireAuthorization(AppAreas.BillingPolicy);
        endpoints.MapGet("/app/billing/invoices/to-print/{centreId:guid}/{month}.pdf",
            async (Guid centreId, string month, HttpContext context, [FromServices] InvoiceService invoices) =>
                Pdf(BillingCalendar.Parse(month) is { } chosen ? await invoices.PdfToPrintAsync(centreId, chosen, context.RequestAborted) : null, context))
            .RequireAuthorization(AppAreas.BillingPolicy);
        return endpoints;
    }

    private static IResult Pdf(InvoiceFile? file, HttpContext context)
    {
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
    }
}
