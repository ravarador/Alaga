using System.Text;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Alaga.Web.Billing;

/// <summary>
/// The billing pages' files (Alberta plan, tasks 14 to 16): an invoice as a PDF, for the centre and for the
/// parent it is made out to, a month's invoices to print, and the record of fees charged and collected as CSV.
/// </summary>
public static class BillingEndpoints
{
    /// <summary>The link to an invoice's PDF.</summary>
    public static string InvoiceUrl(Guid invoiceId) => $"/app/billing/invoices/{invoiceId}.pdf";

    /// <summary>The link to the PDF of a month's invoices that nobody got by email.</summary>
    public static string ToPrintUrl(Guid centreId, DateOnly month) => $"/app/billing/invoices/to-print/{centreId}/{BillingCalendar.Text(month)}.pdf";

    /// <summary>The link to the record of fees from one month to another.</summary>
    public static string FeeRecordUrl(Guid centreId, DateOnly from, DateOnly to) =>
        $"/app/billing/payments/record.csv?centre={centreId}&from={BillingCalendar.Text(from)}&to={BillingCalendar.Text(to)}";

    /// <summary>
    /// GET <see cref="InvoiceUrl"/>, <see cref="ToPrintUrl"/> and <see cref="FeeRecordUrl"/>, for whoever bills
    /// the centre's families; the last for those who may open its claims too. GET <see cref="FamilyInvoiceService.PdfUrl"/>
    /// for whoever the invoice is made out to. Anything else is "not found". No shared cache may keep the file.
    /// The CSV starts with a byte order mark, so Excel shows accented names correctly.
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
        endpoints.MapGet("/app/billing/payments/record.csv",
            async (Guid? centre, string? from, string? to, HttpContext context, [FromServices] PaymentService payments) =>
            {
                if (centre is not { } centreId || BillingCalendar.Parse(from) is not { } first || BillingCalendar.Parse(to) is not { } last
                    || await payments.FeeRecordAsync(centreId, first, last, context.RequestAborted) is not { } record)
                {
                    return Results.NotFound();
                }
                KeepPrivate(context);
                return Results.File([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(record.Csv)], "text/csv; charset=utf-8", record.FileName);
            })
            .RequireAuthorization(AppAreas.BillingPolicy);
        endpoints.MapGet(FamilyInvoiceService.Path + "/{invoiceId:guid}.pdf",
            async (Guid invoiceId, HttpContext context, [FromServices] FamilyInvoiceService invoices) =>
                Pdf(await invoices.PdfAsync(invoiceId, context.RequestAborted), context))
            .RequireAuthorization(AppAreas.ChildrenPolicy);
        return endpoints;
    }

    private static void KeepPrivate(HttpContext context)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }

    private static IResult Pdf(InvoiceFile? file, HttpContext context)
    {
        if (file is null)
        {
            return Results.NotFound();
        }
        KeepPrivate(context);
        // Shown in the browser, to print from there; the name is for saving it.
        var disposition = new ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(file.FileName);
        context.Response.Headers.ContentDisposition = disposition.ToString();
        return Results.File(file.Content, "application/pdf");
    }
}
