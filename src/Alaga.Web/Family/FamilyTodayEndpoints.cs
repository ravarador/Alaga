using Alaga.Web.Components.Pages.App.Family;
using Alaga.Web.Identity;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Alaga.Web.Family;

/// <summary>Where the "Today" part of a child's page asks for what is new (wwwroot/js/family-today.js).</summary>
public static class FamilyTodayEndpoints
{
    public static string PathFor(Guid childId) => $"/app/family/{childId}/today";

    /// <summary>
    /// GET /app/family/{childId}/today?shown={version}, for the child's guardians: the part of the
    /// page (<see cref="FamilyTodayPart"/>) as soon as it differs from the version the page shows, or
    /// "no content" when nothing changed for a while. Anyone else gets "not found".
    /// </summary>
    public static IEndpointRouteBuilder MapFamilyToday(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/app/family/{childId:guid}/today", AnswerAsync)
            .RequireAuthorization(AppAreas.ChildrenPolicy)
            // It waits for something to happen, so the time it takes says nothing about how fast the site is.
            .DisableHttpMetrics();
        return endpoints;
    }

    private static async Task<IResult> AnswerAsync(
        Guid childId, string? shown, HttpContext context, [FromServices] FamilyTodayWatch watch, [FromServices] IHostApplicationLifetime site)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        // The wait ends when the phone goes away, and when the site is being restarted.
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, site.ApplicationStopping);
        try
        {
            return await watch.NextAsync(childId, shown, FamilyTodayWatch.LongestWait, ended.Token) switch
            {
                { IsTheirs: false } => Results.NotFound(),
                { Changed: { } today } => new RazorComponentResult<FamilyTodayPart>(new { Today = today }),
                _ => Results.NoContent(),
            };
        }
        catch (Exception) when (ended.IsCancellationRequested)
        {
            return Results.NoContent();
        }
    }
}
