using System.Globalization;
using System.Text;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace Alaga.Web.Menus;

public static class MenuEndpoints
{
    public const string TemplatePath = "/app/menus/template.csv";

    public const string TemplateFileName = "alaga-menu-template.csv";

    /// <summary>
    /// GET <see cref="TemplatePath"/>: a week's menu headings and a row for each weekday, as UTF-8
    /// with a byte order mark so Excel shows accented food names correctly.
    /// </summary>
    public static IEndpointRouteBuilder MapMenuTemplate(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(TemplatePath, () =>
            Results.File(
                [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(MenuFile.Template())],
                "text/csv; charset=utf-8",
                TemplateFileName))
            .RequireAuthorization(AppAreas.MenusPolicy);
        return endpoints;
    }

    /// <summary>A centre's list of allergies and food restrictions, to print and put up.</summary>
    public static string AllergyListUrl(Guid centreId) => $"{AllergyListService.Path}/{centreId}.pdf";

    /// <summary>
    /// GET a centre's list of allergies and food restrictions as a PDF (gaps in the plan, task 10), for the
    /// people who enter its menu. Anything else, and a list with nobody on it, is "not found". No shared
    /// cache may keep it.
    /// </summary>
    public static IEndpointRouteBuilder MapAllergyList(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(AllergyListService.Path + "/{centreId:guid}.pdf",
            async (Guid centreId, HttpContext context, [FromServices] AllergyListService lists, [FromServices] TimeProvider time) =>
            {
                if (await lists.ForCentreAsync(centreId, context.RequestAborted) is not { Children.Count: > 0 } list)
                {
                    return Results.NotFound();
                }
                var now = time.GetUtcNow();
                return Pdf(context, $"allergy-list-{Alaga.Ratios.CentreTime.DayAt(now, list.TimeZoneId):yyyy-MM-dd}.pdf", AllergyListPdfMaker.Make(list, now));
            })
            .RequireAuthorization(AppAreas.MenusPolicy);
        return endpoints;
    }

    /// <summary>A centre's menu for the week of <paramref name="monday"/> and the week after, to print and put up.</summary>
    public static string MenuUrl(Guid centreId, DateOnly monday) => string.Create(CultureInfo.InvariantCulture, $"/app/menus/{centreId}/{monday:yyyy-MM-dd}.pdf");

    /// <summary>
    /// GET a centre's menu for two weeks as a PDF (gaps in the plan, task 10), for the people who enter it.
    /// Anything else, and a day that isn't a Monday, is "not found".
    /// </summary>
    public static IEndpointRouteBuilder MapMenuToPutUp(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/menus/{centreId:guid}/{monday}.pdf",
            async (Guid centreId, string monday, HttpContext context, [FromServices] MenuService menus, [FromServices] TimeProvider time) =>
                DateOnly.TryParseExact(monday, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first)
                && await menus.ToPutUpAsync(centreId, first, context.RequestAborted) is { } menu
                    ? Pdf(context, $"menu-{monday}.pdf", MenuPdfMaker.Make(menu, time.GetUtcNow()))
                    : Results.NotFound())
            .RequireAuthorization(AppAreas.MenusPolicy);
        return endpoints;
    }

    /// <summary>A PDF shown in the browser, to print from there; the name is for saving it.</summary>
    private static IResult Pdf(HttpContext context, string fileName, byte[] pdf)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        var disposition = new ContentDispositionHeaderValue("inline");
        disposition.SetHttpFileName(fileName);
        context.Response.Headers.ContentDisposition = disposition.ToString();
        return Results.File(pdf, "application/pdf");
    }
}
