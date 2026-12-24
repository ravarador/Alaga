using System.Globalization;
using System.Text.RegularExpressions;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Safety;
using Alaga.Web.Setup;
using Alaga.Web.Staff;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Alaga.UnitTests;

/// <summary>
/// The demo on the public website (/demo) runs wholly in the visitor's browser, on numbers typed in site/demo. These
/// hold it to the rules the app goes by, so that a change in the app doesn't leave the demo behind: first for its centres
/// in Alberta, then for those in Ontario. What a visitor sees and does there is in <c>DemoScreenTests</c>.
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
        Assert.All(scripts, file => Assert.True(Script.Contains(WithoutNotes(Source(Path.GetFileName(file))), StringComparison.Ordinal), $"Run python site/build.py: demo.js hasn't all of {Path.GetFileName(file)}."));
        Assert.EndsWith(WithoutNotes(Source("style.css")).Replace("url(fonts/", "url(/_content/Alaga.Shared/fonts/", StringComparison.Ordinal), Built("demo.css"));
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

    /// <summary>The centres care for five of Alberta's age groups; nobody there is under 12 months or in preschool care.</summary>
    [Fact]
    public void AlbertasRatios_AreTheOnesTheAppGoesBy()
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
    public void AlbertasLimitsOnFees_AreTheOnesTheAppGoesBy()
    {
        var limits = AlbertaFeeRules.Agreement2026;
        var priceList = Only(@"S\.fees\[c\] = \{ full: ([\d.]+), part: ([\d.]+),");

        Assert.Equal(limits.FullTimeLimit, Amount(Only(@"^  full: \{ name: '[^']+', max: ([\d.]+) \},$"), 1));
        Assert.Equal(limits.PartTimeLimit, Amount(Only(@"^  part: \{ name: '[^']+', max: ([\d.]+) \},$"), 1));
        Assert.InRange(Amount(priceList, 1), 1, limits.FullTimeLimit);
        Assert.InRange(Amount(priceList, 2), 1, limits.PartTimeLimit);
    }

    [Fact]
    public void AlbertasCentresClose_OnItsGeneralHolidays()
    {
        var closed = Quoted(Block("ALTA_HOLIDAYS")).Select(Day).ToList();

        Assert.NotEmpty(closed);
        Assert.Equal(
            Enumerable.Range(closed[0].Year, closed[^1].Year - closed[0].Year + 1).SelectMany(year => AlbertaWorkingDays.Holidays(year).Keys).Order().Where(day => day >= closed[0]),
            closed);
        // Its pages look a while ahead of its last day: next month's invoices, and the days off asked for.
        Assert.True(closed[^1] >= LastDay("alberta").AddMonths(6), $"{closed[^1]:yyyy-MM-dd}");
    }

    /// <summary>
    /// The demo goes by Alberta's rules of December 2026. Two of them change in 2027, and until site/demo knows the new ones
    /// its day there never comes later than this. Whoever moves it on changes those rules there too.
    /// </summary>
    [Fact]
    public void AlbertasLastDay_IsAWorkingDay_BeforeItsRulesChange()
    {
        var lastDay = LastDay("alberta");

        Assert.True(AlbertaWorkingDays.IsWorkingDay(lastDay));
        Assert.True(lastDay < ReportableIncidentRules.NewRulesFrom);
        Assert.True(lastDay <= AlbertaFeeRules.Agreement2026.EffectiveTo);
    }

    /// <summary>The centres care for five of Ontario's age groups; no room there is for junior school age alone.</summary>
    [Fact]
    public void OntariosRatios_AreTheOnesTheAppGoesBy()
    {
        var rules = OntarioRules.Ratios2015.Where(r => r.AgeGroup != AgeGroup.JuniorSchoolAge).ToList();
        var groups = Regex.Matches(
            Block("ONT_GROUPS"),
            @"(\w+): \{\s+name: '([^']+)',\s+a: '([^']+)',\s+who: '[^']+',\s+from: (\d+),\s+to: (\d+),\s+staff: (\d+),\s+n: (\d+),\s+rest: (\d+),\s+max: (\d+),\s+of: '(\d+) of (\d+)',\s+naps: (true|false),?\s+\}");

        Assert.All(rules, r => Assert.True(r.ReducedStaff is null or 1)); // `rest` is the children for one staff member
        Assert.Equal(rules.Select(r => r.AgeGroup), groups.Select(g => OntariosGroups[g.Groups[1].Value]));
        Assert.Equal(
            rules.Select(r => (AgeGroupNames.Title(r.AgeGroup), AgeGroupNames.Group(r.AgeGroup), r.MinAgeMonths, r.MaxAgeMonths)),
            groups.Select(g => (g.Groups[2].Value, g.Groups[3].Value, Whole(g, 4), Whole(g, 5))));
        Assert.Equal(
            rules.Select(r => (r.Staff, r.Children, r.ReducedChildren ?? 0, r.MaxGroupSize!.Value, r.QualifiedStaff, r.QualifiedStaffOf)),
            groups.Select(g => (Whole(g, 6), Whole(g, 7), Whole(g, 8), Whole(g, 9), Whole(g, 10), Whole(g, 11))));
        Assert.Equal(rules.Select(r => ReducedRatioWindows.RestPeriodAgeGroups.Contains(r.AgeGroup)), groups.Select(g => g.Groups[12].Value == "true"));
    }

    [Fact]
    public void OntariosReducedRatios_AndAdultsInTheBuilding_AreTheOnesTheAppGoesBy()
    {
        var arrival = Only(@"^  if \(t < OPENS \+ (\d+)\) return OPENS \+ (\d+);$");
        var adults = Only(@"^  return Math\.max\(others >= (\d+) \? 2 : others && 1, infants >= (\d+) \? 2 : infants && 1\);$");

        Assert.Equal((ReducedRatioWindows.LongArrivalMinutes, ReducedRatioWindows.LongArrivalMinutes), (Whole(arrival, 1), Whole(arrival, 2)));
        Assert.Equal(ReducedRatioWindows.LongDepartureMinutes, Whole(Only(@"^  return t >= CLOSES - (\d+) && t < CLOSES \? CLOSES : null;$"), 1));
        Assert.Equal(ReducedRatioWindows.MaxRestPeriodMinutes, int.Parse(InPlace("ontario", @"restMax: (\d+),"), CultureInfo.InvariantCulture));
        Assert.Equal((OntarioRules.Pack2015.TwoAdultsFromChildren, OntarioRules.Pack2015.TwoAdultsFromInfants), (Whole(adults, 1), Whole(adults, 2)));
    }

    /// <summary>
    /// S. 8(5): whether a supervisor counts toward a ratio goes by how many full-time staff the centre needs. All three of the
    /// demo's need so many that theirs never counts, which is all that site/demo knows.
    /// </summary>
    [Fact]
    public void OntariosRooms_AreOnesTheRulesAllow_AndNeedTooManyStaffForASupervisorToCount()
    {
        var rules = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);
        var rooms = Regex.Matches(Block("ONT_ROOMS"), @"\['\w+', '(\w+)', '[^']+', '(\w+)', (\d+), (?:\[\d+, (\d+)\]|null), \d+\]")
            .Select(m => (Centre: m.Groups[1].Value, Rule: rules.For(OntariosGroups[m.Groups[2].Value]), Capacity: Whole(m, 3), RestMinutes: m.Groups[4].Success ? Whole(m, 4) : 0))
            .ToList();

        Assert.Equal(["hil", "lak", "mst"], rooms.Select(r => r.Centre).Distinct().Order());
        Assert.All(rooms, r =>
        {
            Assert.InRange(r.Capacity, 1, r.Rule.MaxGroupSize!.Value);
            Assert.InRange(r.RestMinutes, 0, ReducedRatioWindows.RestPeriodAgeGroups.Contains(r.Rule.AgeGroup) ? ReducedRatioWindows.MaxRestPeriodMinutes : 0);
        });
        Assert.All(rooms.GroupBy(r => r.Centre), centre =>
            Assert.False(RatioGuard.SupervisorCounts(RatioGuard.FullTimeStaffNeeded(centre.Select(r => (r.Rule, r.Capacity))), 0, 24 * 60, rules)));
    }

    /// <summary>A holiday on a weekend is kept on the next weekday that isn't one, the day the app offers a centre.</summary>
    [Fact]
    public void OntariosCentresClose_OnItsPublicHolidays()
    {
        var closed = Quoted(Block("ONT_HOLIDAYS")).Select(Day).ToList();
        var holidays = Enumerable.Range(closed[0].Year, 4)
            .SelectMany(year => HolidayList.Of(Provinces.Ontario, year))
            .Where(h => h.IsPublic && h.Day >= closed[0])
            .Select(h => h.Day)
            .ToList();

        Assert.Equal(holidays.Take(closed.Count), closed);
        // Its pages look a while ahead of its last day, as Alberta's do: the first holiday that isn't there comes later still.
        Assert.True(holidays[closed.Count] > LastDay("ontario").AddMonths(6), $"{holidays[closed.Count]:yyyy-MM-dd}");
    }

    /// <summary>S. 38(1)(c): how long the summary of a serious occurrence stays up goes by business days.</summary>
    [Fact]
    public void OntariosBusinessDays_AreTheOnesTheAppCounts()
    {
        var holidays = Regex.Matches(Block("ONT_NOT_BUSINESS"), @"'([\d-]+)': (['""])(.+?)\2,").Select(m => (Day: Day(m.Groups[1].Value), Name: m.Groups[3].Value)).ToList();

        Assert.Equal(OntarioBusinessDays.HolidaysBetween(holidays[0].Day, new DateOnly(holidays[^1].Day.Year, 12, 31)), holidays);
        Assert.True(holidays[^1].Day > OntarioBusinessDays.PostingLastDay(LastDay("ontario")), $"{holidays[^1].Day:yyyy-MM-dd}");
        Assert.Equal(OntarioBusinessDays.PostingBusinessDays, Whole(Only(@"^  for \(let n = 0; n < (\d+); \) \{$"), 1));
    }

    [Fact]
    public void OntariosLastDay_IsOneItsCentresAreOpen()
    {
        var lastDay = LastDay("ontario");

        Assert.False(lastDay.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday);
        Assert.DoesNotContain(HolidayList.Of(Provinces.Ontario, lastDay.Year), h => h.IsPublic && h.Day == lastDay);
    }

    /// <summary>O. Reg. 197/26: training on every policy, missing child drills, and families told of hazards. The demo goes past the day they start.</summary>
    [Fact]
    public void WhatOntarioAsksFrom2027_StartsOnTheAppsDay()
    {
        var from = Day(Only(@"^const ONT_2027 = '([\d-]+)';$").Groups[1].Value);
        var drill = DrillRules.RulesIn(Provinces.Ontario).Single(r => r.Kind == SafetyDrillKind.MissingChildDrill);
        var due = Only(@"due = lastOne \? addMonths\(lastOne, (\d+)\) : '([\d-]+)';");

        Assert.Equal(TrainingRules.RequiredFrom(Provinces.Ontario), from);
        Assert.Equal(HazardRules.NoticeFrom, from);
        Assert.Equal(drill.EffectiveFrom, from);
        Assert.Equal((drill.EveryMonths, from.AddMonths(drill.EveryMonths).AddDays(-1)), (Whole(due, 1), Day(due.Groups[2].Value)));
    }

    [Fact]
    public void ASeriousOccurrence_HasTheAppsKinds_Steps_AndHours()
    {
        var categories = SeriousOccurrenceRules.Categories;
        var withSubcategory = Only(@"^const occNeedsSub = cat => cat === (\d) \|\| cat === (\d);$");

        Assert.Equal(categories.SelectMany(c => SeriousOccurrenceRules.Subcategories(c).Prepend(SeriousOccurrenceRules.Describe(c))), Quoted(Block("OCC_KINDS")));
        Assert.Equal(categories.Where(SeriousOccurrenceRules.NeedsSubcategory), [categories[Whole(withSubcategory, 1) - 1], categories[Whole(withSubcategory, 2) - 1]]);
        Assert.Equal(SeriousOccurrenceRules.ReportWithin.TotalMinutes, Whole(Only(@"^const occDue = o => o\.aware \+ (\d+);$"), 1));

        // The steps, in the app's words and order. The one to the children's aid society is for abuse or neglect alone.
        var steps = Cited(Block("OCC_STEPS"));
        var checklist = SeriousOccurrenceRules.Checklist(SeriousOccurrenceCategory.AbuseOrNeglect, []);
        IEnumerable<string> Each(string key) => Regex.Matches(steps, $@"^    {key}:\s+(['""`])(.+)\1,$", RegexOptions.Multiline).Select(m => m.Groups[2].Value);
        Assert.Equal(checklist.Select(item => item.Label), Each("text"));
        Assert.Equal(checklist.Select(item => item.Source), Each("src"));
        Assert.Equal(checklist.Select(item => item.ReferenceLabel).OfType<string>(), Each("ref"));
        Assert.Equal(checklist.Select(item => SeriousOccurrenceRules.StepText(item.Kind)), Each("done"));
        Assert.Equal(
            Assert.Single(categories, c => SeriousOccurrenceRules.Checklist(c, []).Count == checklist.Count),
            categories[Whole(Only(@"filter\(key => key !== 'aid' \|\| o\.cat === (\d)\)"), 1) - 1]);
    }

    [Fact]
    public void OntariosPolicies_StaffRecords_AndImmunizationVisits_AreTheOnesTheAppKeeps()
    {
        var kinds = CredentialRules.KindsIn(Provinces.Ontario);

        Assert.Equal(TrainingRules.ListedIn(Provinces.Ontario).Select(p => TrainingRules.NameOf(p.Key)), Quoted(InPlace("ontario", @"policies: \[(.*?)\],$")));
        Assert.Equal(kinds.Select(k => CredentialRules.Describe(k, Provinces.Ontario)), Quoted(InPlace("ontario", @"creds: \{(.*?)\},$")));
        Assert.Equal(kinds.Select(k => CredentialRules.Short(k, Provinces.Ontario)), Quoted(InPlace("ontario", @"credShort: \{(.*?)\},$")));
        Assert.Equal(ImmunizationRules.VisitAgesInMonths, Block("ONT_VISITS").Split(',').Select(months => int.Parse(months, CultureInfo.InvariantCulture)));
    }

    /// <summary>A sentence of the demo that cites Ontario's regulation is the app's own, so whoever checks the one has checked the other.</summary>
    [Fact]
    public void WhatItSaysOfOntariosRules_IsInTheAppsWords()
    {
        var (last2026, first2027) = (new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 1));
        var script = Cited(Script);

        Assert.All(
            [
                DrillRules.Keeping(Provinces.Ontario),
                HazardRules.NoticeText(HazardNotice.NotNeeded),
                HazardRules.NoticeText(HazardNotice.NotYetRequired),
                HazardRules.NoticeText(HazardNotice.Due),
                ImmunizationRules.StateOf(null, null, last2026, Provinces.Ontario).Text,
                ProvinceTexts.PostedMenus(Provinces.Ontario)!,
                ProvinceTexts.ChangedDocument(Provinces.Ontario),
                ProvinceTexts.RoomSleepChecks(Provinces.Ontario),
                TrainingRules.Asks(Provinces.Ontario, first2027)["Ontario".Length..], // before that it starts "From January 1, 2027, Ontario"
            ],
            sentence => Assert.Contains(sentence, script, StringComparison.Ordinal));
        Assert.Equal($"From January 1, 2027, {TrainingRules.Asks(Provinces.Ontario, first2027)}", TrainingRules.Asks(Provinces.Ontario, last2026));
    }

    /// <summary>What site/demo calls Ontario's age groups.</summary>
    private static readonly Dictionary<string, AgeGroup> OntariosGroups = new()
    {
        ["inf"] = AgeGroup.Infant,
        ["tod"] = AgeGroup.Toddler,
        ["pre"] = AgeGroup.Preschool,
        ["kin"] = AgeGroup.Kindergarten,
        ["sch"] = AgeGroup.PrimaryJuniorSchoolAge,
    };

    private static DateOnly LastDay(string province) => Day(InPlace(province, @"lastDay: '([\d-]+)',$"));

    /// <summary>What the script holds in one of its lists or tables, between the brackets.</summary>
    private static string Block(string name) => Only($@"^const {name} = [\[{{](.*?)[\]}}];$", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value;

    /// <summary>What the script has of one province alone: what the pattern's first group takes.</summary>
    private static string InPlace(string province, string pattern)
    {
        var place = Only($@"^PLACES\.{province} = \{{$(.*?)^\}};$", RegexOptions.Multiline | RegexOptions.Singleline).Groups[1].Value;
        return Assert.Single(Regex.Matches(place, "^  " + pattern, RegexOptions.Multiline | RegexOptions.Singleline)).Groups[1].Value;
    }

    /// <summary>The texts in quotes, in order.</summary>
    private static IEnumerable<string> Quoted(string script) => Regex.Matches(script, @"'([^'\n]*)'|""([^""\n]*)""").Select(m => m.Groups[1].Value + m.Groups[2].Value);

    /// <summary>With the regulation's name where the script names it by its constant.</summary>
    private static string Cited(string script) => script.Replace("${ONT_REG}", Only(@"^const ONT_REG = '([^']+)';$").Groups[1].Value, StringComparison.Ordinal);

    private static Match Only(string pattern, RegexOptions options = RegexOptions.Multiline) => Assert.Single(Regex.Matches(Script, pattern, options));

    private static int Whole(Match match, int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    private static decimal Amount(Match match, int group) => decimal.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? Policy(IDocument page) => page.QuerySelector("meta[http-equiv='Content-Security-Policy']")?.GetAttribute("content");

    private static IDocument Page(string html) => new HtmlParser().ParseDocument(html);

    private static string Source(string file) => Read(Path.Combine(SourceFolder, file));

    /// <summary>As build.py copies a file: every note on lines of its own stays behind.</summary>
    private static string WithoutNotes(string text) =>
        Regex.Replace(text, @"^[ \t]*(?://[^\n]*|/\*(?:(?!\*/).)*\*/)[ \t]*\n", "", RegexOptions.Multiline | RegexOptions.Singleline);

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
