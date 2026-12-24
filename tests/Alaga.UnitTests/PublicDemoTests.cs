using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Web.Safety;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Alaga.UnitTests;

/// <summary>
/// The demo on the public website (/demo) runs wholly in the visitor's browser, on numbers typed in site/demo. These
/// hold it to the rules the app goes by, so that a change in the app doesn't leave the demo behind. What a visitor sees
/// and does there is in <c>DemoScreenTests</c>.
/// </summary>
public class PublicDemoTests
{
    private static readonly string Root = FindRoot();
    private static readonly string SourceFolder = Path.Combine(Root, "site", "demo");
    private static readonly string Script = Built("demo.js");

    /// <summary>A change in site/demo reaches visitors only once <c>python site/build.py</c> has run.</summary>
    [Fact]
    public void TheWebAppsCopy_IsWhatIsInSiteDemo()
    {
        var scripts = Directory.GetFiles(SourceFolder, "*.js");
        var (source, built) = (Page(Source("page.html")), Page(Built("demo.html")));

        Assert.NotEmpty(scripts);
        Assert.All(scripts, file => Assert.True(Script.Contains(Source(Path.GetFileName(file)), StringComparison.Ordinal), $"Run python site/build.py: demo.js hasn't all of {Path.GetFileName(file)}."));
        Assert.EndsWith(Source("style.css").Replace("url(fonts/", "url(/_content/Alaga.Shared/fonts/", StringComparison.Ordinal), Built("demo.css"));
        Assert.Equal(source.Title, built.Title);
        Assert.Equal(source.Body!.TextContent, built.Body!.TextContent);
        Assert.Equal(Policy(source), Policy(built));
    }

    /// <summary>Its foot says that nothing a visitor types is saved or sent. The browser holds the page to it.</summary>
    [Fact]
    public void ThePage_MayLoadItsOwnFiles_AndSendNothing()
    {
        Assert.Equal(
            "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; font-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'none'",
            Policy(Page(Built("demo.html"))));
        Assert.DoesNotMatch(@"localStorage|sessionStorage|indexedDB|document\.cookie", Script);
    }

    [Fact]
    public void ItsFonts_AreTheAppsOwn()
    {
        var fonts = Regex.Matches(Built("demo.css"), @"url\(/_content/Alaga\.Shared/fonts/([^)]+)\)").Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(fonts);
        Assert.All(fonts, font => Assert.True(File.Exists(Path.Combine(Root, "src", "Alaga.Shared", "wwwroot", "fonts", font)), font));
    }

    /// <summary>Its centres care for five of Alberta's age groups; nobody there is under 12 months or in preschool care.</summary>
    [Fact]
    public void ItsRatios_AreTheOnesTheAppGoesBy()
    {
        var groups = Regex.Matches(Script, @"^  \w+: \{ name: '[^']+', n: (\d+), rest: (\d+), max: (\d+), of: (\d+), from: (\d+), to: (\d+), care: '([^']+)' \},$", RegexOptions.Multiline);

        Assert.Equal(
            AlbertaRules.Ratios2021
                .Where(r => r.AgeGroup is not (AgeGroup.InfantUnder12Months or AgeGroup.PreschoolCareUnder3Years or AgeGroup.PreschoolCare3YearsAndOlder))
                .Select(r => (r.Children, r.ReducedChildren ?? 0, r.MaxGroupSize!.Value, r.QualifiedStaffOf, r.MinAgeMonths, r.MaxAgeMonths)),
            groups.Select(g => (Whole(g, 1), Whole(g, 2), Whole(g, 3), Whole(g, 4), Whole(g, 5), Whole(g, 6))));
        Assert.Equal(AlbertaRules.Pack2021.TwoAdultsFromChildren, Whole(Only(@"need = n >= (\d+) \? 2 : 1"), 1));
    }

    [Fact]
    public void ItsLimitsOnFees_AreTheOnesTheAppGoesBy()
    {
        var limits = AlbertaFeeRules.Agreement2026;
        var priceList = Only(@"S\.fees\[c\] = \{ full: ([\d.]+), part: ([\d.]+),");

        Assert.Equal(limits.FullTimeLimit, Amount(Only(@"^  full: \{ name: '[^']+', max: ([\d.]+) \},$"), 1));
        Assert.Equal(limits.PartTimeLimit, Amount(Only(@"^  part: \{ name: '[^']+', max: ([\d.]+) \},$"), 1));
        Assert.InRange(Amount(priceList, 1), 1, limits.FullTimeLimit);
        Assert.InRange(Amount(priceList, 2), 1, limits.PartTimeLimit);
    }

    [Fact]
    public void ItsCentresClose_OnAlbertasGeneralHolidays()
    {
        var closed = Regex.Matches(Only(@"const HOLIDAYS = \[(.*?)\];", RegexOptions.Singleline).Groups[1].Value, @"'([\d-]+)'").Select(m => Day(m.Groups[1].Value)).ToList();

        Assert.NotEmpty(closed);
        Assert.Equal(
            Enumerable.Range(closed[0].Year, closed[^1].Year - closed[0].Year + 1).SelectMany(year => AlbertaWorkingDays.Holidays(year).Keys).Order().Where(day => day >= closed[0]),
            closed);
        // Its pages look a while ahead of its last day: next month's invoices, and the days off asked for.
        Assert.True(closed[^1] >= LastDay.AddMonths(6), $"{closed[^1]:yyyy-MM-dd}");
    }

    /// <summary>
    /// The demo goes by the rules of December 2026. Two of them change in 2027, and until site/demo knows the new ones its
    /// day never comes later than this. Whoever moves it on changes those rules there too.
    /// </summary>
    [Fact]
    public void ItsLastDay_IsAWorkingDay_BeforeItsRulesChange()
    {
        Assert.True(AlbertaWorkingDays.IsWorkingDay(LastDay));
        Assert.True(LastDay < ReportableIncidentRules.NewRulesFrom);
        Assert.True(LastDay <= AlbertaFeeRules.Agreement2026.EffectiveTo);
    }

    private static DateOnly LastDay => Day(Only(@"^const LAST_DAY = '([\d-]+)';$").Groups[1].Value);

    private static Match Only(string pattern, RegexOptions options = RegexOptions.Multiline) => Assert.Single(Regex.Matches(Script, pattern, options));

    private static int Whole(Match match, int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    private static decimal Amount(Match match, int group) => decimal.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? Policy(IDocument page) => page.QuerySelector("meta[http-equiv='Content-Security-Policy']")?.GetAttribute("content");

    private static IDocument Page(string html) => new HtmlParser().ParseDocument(html);

    private static string Source(string file) => Read(Path.Combine(SourceFolder, file));

    private static string Built(string file) => Read(Path.Combine(Root, "src", "Alaga.Web", "wwwroot", "site", file));

    // Git on Windows may have changed the ends of the lines.
    private static string Read(string path) => File.ReadAllText(path).ReplaceLineEndings("\n");

    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Alaga.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("Couldn't find the repository root (Alaga.slnx) above " + AppContext.BaseDirectory);
    }
}
