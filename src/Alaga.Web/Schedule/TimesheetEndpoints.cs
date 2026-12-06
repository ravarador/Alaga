using System.Globalization;
using System.Text;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Schedule;

/// <summary>The timesheets' CSV for payroll (Milestone 3.4, task 6).</summary>
public static class TimesheetEndpoints
{
    public const string CsvPath = "/app/schedule/timesheets.csv";

    /// <summary>
    /// GET <see cref="CsvPath"/>?centre=…&amp;from=yyyy-MM-dd&amp;to=yyyy-MM-dd, for the centre's
    /// managers: the pay period as CSV, UTF-8 with a byte order mark so Excel shows accented names
    /// correctly. Anything else is "not found". No shared cache may keep the file.
    /// </summary>
    public static IEndpointRouteBuilder MapTimesheetCsv(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(CsvPath, async (Guid? centre, string? from, string? to, HttpContext context, [FromServices] TimesheetService sheets) =>
        {
            if (centre is not { } centreId || Day(from) is not { } first || Day(to) is not { } last
                || await sheets.SheetAsync(centreId, first, last, context.RequestAborted) is not { } sheet)
            {
                return Results.NotFound();
            }
            context.Response.Headers.CacheControl = "private, no-store";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            return Results.File([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(TimesheetRules.Csv(sheet))],
                "text/csv; charset=utf-8", TimesheetRules.FileName(sheet));
        })
            .RequireAuthorization(AppAreas.SchedulePolicy);
        return endpoints;
    }

    private static DateOnly? Day(string? value) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
