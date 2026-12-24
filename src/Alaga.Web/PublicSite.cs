using Microsoft.AspNetCore.Rewrite;

namespace Alaga.Web;

/// <summary>
/// Alaga's public website: plain pages that <c>site/build.py</c> writes to <c>wwwroot/site</c>.
/// They're served at clean addresses, and the Blazor app keeps everything else, such as /status.
/// One of them is the demo, a day at a made-up centre that runs wholly in the visitor's browser: it
/// has no part in the app and none of its data.
/// </summary>
public static class PublicSite
{
    /// <summary>Each website address and the page in wwwroot that it shows.</summary>
    public static readonly IReadOnlyDictionary<string, string> Pages = new Dictionary<string, string>
    {
        ["/"] = "site/index.html",
        ["/day"] = "site/day.html",
        ["/rules"] = "site/rules.html",
        ["/alberta"] = "site/alberta.html",
        ["/billing"] = "site/billing.html",
        ["/start"] = "site/start.html",
        ["/demo"] = "site/demo.html",
    };

    /// <summary>Points the website's addresses at its pages. Call it before <c>UseRouting</c>, so the static files are matched.</summary>
    public static IApplicationBuilder UsePublicSite(this IApplicationBuilder app)
    {
        var rules = new RewriteOptions();
        foreach (var (address, file) in Pages)
        {
            // The rewriter matches the path without its leading slash, so "/" is "" and "/day" is "day" (or "day/").
            var pattern = address == "/" ? "^$" : "^" + address.TrimStart('/') + "/?$";
            rules.AddRewrite(pattern, file, skipRemainingRules: true);
        }

        return app.UseRewriter(rules);
    }
}
