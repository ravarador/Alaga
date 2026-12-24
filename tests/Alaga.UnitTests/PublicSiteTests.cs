using Alaga.Data.Rules;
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
        ["/demo"] = Demo,
    };

    // A page of its own kind, with its own look and script. What it says and does is in PublicDemoTests.
    private const string Demo = "demo.html";

    // Addresses outside the website that its pages may link to.
    private static readonly string[] AppPages = ["/status"];

    private static readonly string SiteFolder = FindSiteFolder();

    private static readonly string DemoScript = File.ReadAllText(Path.Combine(SiteFolder, "demo.js"));

    public static TheoryData<string> PageFiles => new(Pages.Values);

    [Theory]
    [MemberData(nameof(PageFiles))]
    public void PageIsACompleteDocument(string file)
    {
        var page = Load(file);
        var shared = file == Demo ? "demo" : "site";

        Assert.Equal("en", page.DocumentElement.GetAttribute("lang"));
        Assert.Contains("Alaga", page.Title);
        Assert.Single(page.QuerySelectorAll("h1"));
        Assert.False(string.IsNullOrWhiteSpace(page.QuerySelector("meta[name=description]")?.GetAttribute("content")));
        Assert.NotNull(page.QuerySelector($"link[rel=stylesheet][href='/site/{shared}.css']"));
        Assert.NotNull(page.QuerySelector($"script[src='/site/{shared}.js']"));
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

            // What follows /demo# is for its script, which has a centre in each of its provinces.
            if (!string.IsNullOrEmpty(fragment)
                && (path == "/demo" ? !DemoScript.Contains($"\nPLACES.{fragment} = {{", StringComparison.Ordinal) : target.GetElementById(fragment) is null))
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

    // Alberta's own page has a form of its own, which needn't ask.
    [Theory]
    [InlineData("index.html")]
    [InlineData("day.html")]
    [InlineData("rules.html")]
    [InlineData("billing.html")]
    [InlineData("start.html")]
    public void PilotFormIsForBothProvinces(string file)
    {
        var pilot = Load(file).GetElementById("pilot")!;

        Assert.Contains("licensed centres in Ontario and Alberta", pilot.TextContent);
        Assert.Equal(["Choose one", "Ontario", "Alberta", "Another province or territory"], pilot.QuerySelectorAll("#pv option").Select(o => o.TextContent));
    }

    /// <summary>The home page shows the parts of the province chosen on it, and its script chooses one by the visitor's time zone.</summary>
    [Fact]
    public void TheHomePageLeadsToTheDemosCentreInTheProvinceItShows()
    {
        var links = Load("index.html").QuerySelectorAll("a.btn[href^='/demo']");

        Assert.Equal(["/demo#ontario", "/demo#alberta"], links.Select(a => a.GetAttribute("href")));
        Assert.Equal(["p-on", "p-ab"], links.Select(a => a.ClassList.Single(name => name.StartsWith("p-", StringComparison.Ordinal))));
        Assert.All(links, a => Assert.Equal("Try the demo", a.TextContent));
    }

    // The website's numbers are typed by hand, so these hold them to the rule packs the app goes by.
    [Fact]
    public void OntariosRatiosAreTheOnesTheAppGoesBy()
    {
        var rows = Rows("index.html", "#ontario .p-on tbody tr");

        // Junior school age, the last group in the pack, isn't on the page.
        Assert.Equal(
            OntarioRules.Ratios2015.SkipLast(1).Select(r => (AgeGroupNames.Title(r.AgeGroup).Replace(" school age", ""), $"{r.Staff} : {r.Children}", $"{r.MaxGroupSize}")),
            rows.Select(cells => (cells[0], cells[2], cells[3])));
    }

    [Theory]
    [InlineData("index.html", "#ontario .p-ab tbody tr")]
    [InlineData("alberta.html", "#ratios tbody tr")]
    public void AlbertasRatiosAreTheOnesTheAppGoesBy(string file, string rows) =>
        Assert.Equal(
            AlbertaRules.Ratios2021.Select(r => (
                $"{r.Staff} : {r.Children}",
                r.ReducedChildren is { } atRest ? $"{r.ReducedStaff} : {atRest}" : "None",
                r.MaxGroupSize is { } most ? $"{most}" : "None set")),
            Rows(file, rows).Select(cells => (cells[2], cells[3], cells[4])));

    [Fact]
    public void AlbertasFeeLimitsAreTheOnesTheAppGoesBy()
    {
        var limits = AlbertaFeeRules.Agreement2026;

        Assert.Contains(
            FormattableString.Invariant($"${limits.FullTimeLimit:0.00} a month for 100 hours or more and ${limits.PartTimeLimit:0} for 50 to 99, until {limits.EffectiveTo:MMMM d, yyyy}"),
            Load("alberta.html").GetElementById("invoices")!.TextContent);
        // The home page's invoice for a child in full-time care.
        Assert.Contains(FormattableString.Invariant($"Full time, December${limits.FullTimeLimit:0.00}"), Load("index.html").GetElementById("features")!.TextContent);
    }

    [Theory]
    [InlineData("site.css")]
    [InlineData("site.js")]
    [InlineData("demo.css")]
    [InlineData("demo.js")]
    public void SharedFilesArePresent(string file) => Assert.True(File.Exists(Path.Combine(SiteFolder, file)));

    /// <summary>Anyone can read what the website serves. The notes that name files of the app's code stay in site/.</summary>
    [Fact]
    public void NoFileNamesTheAppsCode()
    {
        var files = Directory.GetFiles(SiteFolder);

        Assert.NotEmpty(files);
        Assert.All(files, file => Assert.DoesNotMatch(@"\w\.(cs|cshtml|csproj|razor|py|ps1|md)\b|\b(src|tests|docs)/", File.ReadAllText(file)));
    }

    // Each row's cells: the heading first, then the numbers.
    private static List<List<string>> Rows(string file, string rows) =>
        [.. Load(file).QuerySelectorAll(rows).Select(row => row.Children.Select(cell => cell.TextContent.Trim()).ToList())];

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
