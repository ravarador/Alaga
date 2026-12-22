using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Alaga.UnitTests;

/// <summary>
/// Checks the public website's pages as committed in src/Alaga.Web/wwwroot/site (built by site/build.py):
/// every page is complete, and every link goes to a page, asset or section that exists.
/// </summary>
public class PublicSiteTests
{
    // The addresses the web app serves (src/Alaga.Web/PublicSite.cs) and the file behind each.
    private static readonly Dictionary<string, string> Pages = new()
    {
        ["/"] = "index.html",
        ["/day"] = "day.html",
        ["/rules"] = "rules.html",
        ["/alberta"] = "alberta.html",
        ["/billing"] = "billing.html",
        ["/start"] = "start.html",
    };

    // Addresses outside the website that its pages may link to.
    private static readonly string[] AppPages = ["/status"];

    private static readonly string SiteFolder = FindSiteFolder();

    public static TheoryData<string> PageFiles => new(Pages.Values);

    [Theory]
    [MemberData(nameof(PageFiles))]
    public void PageIsACompleteDocument(string file)
    {
        var page = Load(file);

        Assert.Equal("en", page.DocumentElement.GetAttribute("lang"));
        Assert.Contains("Alaga", page.Title);
        Assert.Single(page.QuerySelectorAll("h1"));
        Assert.False(string.IsNullOrWhiteSpace(page.QuerySelector("meta[name=description]")?.GetAttribute("content")));
        Assert.NotNull(page.QuerySelector("link[rel=stylesheet][href='/site/site.css']"));
        Assert.NotNull(page.QuerySelector("script[src='/site/site.js']"));
    }

    [Theory]
    [MemberData(nameof(PageFiles))]
    public void EveryLinkGoesSomewhereThatExists(string file)
    {
        var page = Load(file);
        var broken = new List<string>();

        foreach (var href in page.QuerySelectorAll("a[href]").Select(a => a.GetAttribute("href")!))
        {
            if (href.StartsWith("https://", StringComparison.Ordinal))
            {
                continue;
            }

            var hash = href.IndexOf('#');
            var path = hash < 0 ? href : href[..hash];
            var fragment = hash < 0 ? null : href[(hash + 1)..];

            IDocument target;
            if (path.Length == 0)
            {
                target = page;
            }
            else if (Pages.TryGetValue(path, out var targetFile))
            {
                target = Load(targetFile);
            }
            else
            {
                if (!AppPages.Contains(path))
                {
                    broken.Add(href);
                }

                continue;
            }

            if (!string.IsNullOrEmpty(fragment) && target.GetElementById(fragment) is null)
            {
                broken.Add(href);
            }
        }

        Assert.Empty(broken);
    }

    [Theory]
    [MemberData(nameof(PageFiles))]
    public void FooterLinksToSystemStatus(string file)
    {
        var page = Load(file);

        var link = page.QuerySelector("footer nav a[href='/status']");
        Assert.NotNull(link);
        Assert.Equal("System status", link.TextContent);
    }

    [Theory]
    [MemberData(nameof(PageFiles))]
    public void PilotFormSaysNothingWasSent(string file)
    {
        // Pilot applications aren't open yet: the form must not post anywhere, and its note says so.
        foreach (var form in Load(file).QuerySelectorAll("form"))
        {
            Assert.True(form.HasAttribute("data-preview"));
            Assert.False(form.HasAttribute("action"));
            Assert.Contains("nothing was sent", form.GetAttribute("data-note"));
        }
    }

    [Fact]
    public void SharedFilesArePresent()
    {
        Assert.True(File.Exists(Path.Combine(SiteFolder, "site.css")));
        Assert.True(File.Exists(Path.Combine(SiteFolder, "site.js")));
    }

    private static IDocument Load(string file) =>
        new HtmlParser().ParseDocument(File.ReadAllText(Path.Combine(SiteFolder, file)));

    private static string FindSiteFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Alaga.slnx")))
            {
                return Path.Combine(dir.FullName, "src", "Alaga.Web", "wwwroot", "site");
            }
        }

        throw new DirectoryNotFoundException("Couldn't find the repository root (Alaga.slnx) above " + AppContext.BaseDirectory);
    }
}
