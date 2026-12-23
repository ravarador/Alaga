using System.Text.RegularExpressions;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 1: every centre's times are right on any machine, including a Windows server
/// or tablet that hasn't heard that Alberta, British Columbia, Manitoba, the Northwest Territories
/// and northwestern Ontario kept summer time on November 1, 2026. CI runs these on Windows too.
/// </summary>
public class CentreTimeTests
{
    /// <summary>
    /// Hours from UTC on October 31, 2026; November 2, 2026; January 1, 2027; and July 1, 2027.
    /// Source: the IANA time zone database, release 2026f.
    /// </summary>
    public static TheoryData<string, double, double, double, double> Clocks => new()
    {
        { "America/St_Johns", -2.5, -3.5, -3.5, -2.5 },
        { "America/Goose_Bay", -3, -4, -4, -3 },
        { "America/Halifax", -3, -4, -4, -3 },
        { "America/Moncton", -3, -4, -4, -3 },
        { "America/Blanc-Sablon", -4, -4, -4, -4 },
        { "America/Toronto", -4, -5, -5, -4 },
        { "America/Iqaluit", -4, -5, -5, -4 },
        { "America/Atikokan", -5, -5, -5, -5 },
        { "America/Winnipeg", -5, -5, -5, -5 },
        { "America/Rankin_Inlet", -5, -6, -6, -5 },
        { "America/Regina", -6, -6, -6, -6 },
        { "America/Edmonton", -6, -6, -6, -6 },
        { "America/Inuvik", -6, -6, -6, -6 },
        { "America/Cambridge_Bay", -6, -7, -7, -6 },
        { "America/Vancouver", -7, -7, -7, -7 },
        { "America/Dawson_Creek", -7, -7, -7, -7 },
        { "America/Whitehorse", -7, -7, -7, -7 },
    };

    /// <summary>The four zones whose clocks changed in March 2026 and then never again.</summary>
    private static readonly Dictionary<string, double> StoppedIn2026 = new()
    {
        ["America/Winnipeg"] = -5, ["America/Edmonton"] = -6, ["America/Inuvik"] = -6, ["America/Vancouver"] = -7,
    };

    [Fact]
    public void EveryZone_HasItsClocksChecked() =>
        Assert.Equal(CentreTime.Ids.Order(), Clocks.Select(row => (string)row[0]).Order());

    [Theory]
    [MemberData(nameof(Clocks))]
    public void AZone_IsRight_OnThisMachine_OnAnOldOne_AndOnOneWithNoTimeData(string id, double october, double november, double newYear, double july)
    {
        foreach (var zone in new[] { CentreTime.Zone(id), CentreTime.Find(id, OldMachine), CentreTime.Find(id, _ => null) })
        {
            Assert.Equal(id, zone.Id);
            double At(int year, int month, int day) => zone.GetUtcOffset(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero)).TotalHours;
            Assert.Equal((october, november, newYear, july), (At(2026, 10, 31), At(2026, 11, 2), At(2027, 1, 1), At(2027, 7, 1)));
        }
    }

    [Theory]
    [InlineData("America/Winnipeg")]
    [InlineData("America/Edmonton")]
    [InlineData("America/Inuvik")]
    [InlineData("America/Vancouver")]
    public void ClocksThatStopped_StayPut_ThroughTheNewYearAndEveryMarch(string id)
    {
        var offset = TimeSpan.FromHours(StoppedIn2026[id]);
        // From the last change, in March 2026, through 2030, each hour, both from UTC and to it.
        foreach (var zone in new[] { CentreTime.Zone(id), CentreTime.Find(id, OldMachine), CentreTime.Find(id, _ => null) })
        {
            for (var moment = new DateTimeOffset(2026, 3, 9, 0, 0, 0, TimeSpan.Zero); moment.Year < 2031; moment = moment.AddHours(1))
            {
                Assert.True(zone.GetUtcOffset(moment) == offset, $"{id} at {moment:u}: {zone.GetUtcOffset(moment)}");
                var local = moment.ToOffset(offset).DateTime;
                Assert.True(zone.GetUtcOffset(local) == offset, $"{id} at {local:s} local: {zone.GetUtcOffset(local)}");
            }
        }
    }

    [Fact]
    public void AlagasOwnDefinitions_MatchTheMachines_WhereNothingChangedIn2026()
    {
        // An independent check of the definitions used where a machine's data is old: these zones'
        // rules are years old, so every machine has them.
        foreach (var id in CentreTime.Ids.Except(StoppedIn2026.Keys))
        {
            var machine = TimeZoneInfo.FindSystemTimeZoneById(id);
            var alagas = CentreTime.Find(id, _ => null);
            for (var moment = new DateTimeOffset(2021, 1, 1, 0, 0, 0, TimeSpan.Zero); moment.Year < 2031; moment = moment.AddHours(1))
            {
                Assert.True(machine.GetUtcOffset(moment) == alagas.GetUtcOffset(moment),
                    $"{id} at {moment:u}: the machine has {machine.GetUtcOffset(moment)}, Alaga {alagas.GetUtcOffset(moment)}");
            }
        }
    }

    [Fact]
    public void AnOldMachine_IsNoticed_ForTheZonesItHasWrong()
    {
        Assert.Equal(StoppedIn2026.Keys.Order(), CentreTime.OldOn(OldMachine).Order());
        Assert.Equal(CentreTime.Ids.Order(), CentreTime.OldOn(_ => null).Order());
        Assert.Empty(CentreTime.OldOn(id => CentreTime.Ids.Contains(id) ? CentreTime.Zone(id) : null));
    }

    [Fact]
    public void AWindowsMachineWithTheUpdate_IsCurrent_EvenWhenItsTableOfNamesIsOld()
    {
        // Windows calls the new zones "Alberta Standard Time" and so on. Until its table of IANA
        // names follows, "America/Edmonton" still finds the old "Mountain Standard Time".
        TimeZoneInfo? Updated(string id) => id switch
        {
            "Alberta Standard Time" => TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(-6), id, id),
            "British Columbia Standard Time" => TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(-7), id, id),
            "Manitoba Standard Time" => TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(-5), id, id),
            _ => OldMachine(id),
        };
        Assert.Empty(CentreTime.OldOn(Updated));
        // The centre's times still come from Alaga's definition, not from the old zone.
        Assert.Equal(TimeSpan.FromHours(-6), CentreTime.Find("America/Edmonton", Updated).GetUtcOffset(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void AZoneThatIsAnHourOutAtNewYear_IsNotUsed()
    {
        // How .NET can read Windows's two rules, one to the end of 2026 and one from 2027
        // (https://github.com/dotnet/runtime/issues/136894): the last hour of 2026 comes out in winter time.
        var hour = TimeSpan.FromHours(1);
        var forward = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
        var lastMoment = TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 23, 59, 59, 999), 12, 31);
        var hourOut = TimeZoneInfo.CreateCustomTimeZone("America/Edmonton", TimeSpan.FromHours(-6), "", "", "",
            [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31), hour, forward, lastMoment, -hour)]);
        var lastHour = new DateTime(2026, 12, 31, 23, 30, 0);
        Assert.Equal(TimeSpan.FromHours(-7), hourOut.GetUtcOffset(lastHour));

        Assert.Equal(TimeSpan.FromHours(-6), CentreTime.Find("America/Edmonton", _ => hourOut).GetUtcOffset(lastHour));
        // The machine's data is still current: only the reading of it is out, and Alaga avoids that.
        Assert.Empty(CentreTime.OldOn(id => id == "America/Edmonton" ? hourOut : CentreTime.Zone(id)));
    }

    [Theory]
    [InlineData("America/Toronto", 22)]
    [InlineData("America/Winnipeg", 22)]
    [InlineData("America/Edmonton", 21)]
    [InlineData("America/Vancouver", 21)]
    public void Today_IsTheCentresOwnDate(string id, int day) =>
        // 5:30 UTC is 12:30 AM in Toronto and Winnipeg, and 11:30 PM the evening before in Calgary.
        Assert.Equal(new DateOnly(2026, 12, day), CentreTime.DayAt(new DateTimeOffset(2026, 12, 22, 5, 30, 0, TimeSpan.Zero), id));

    [Fact]
    public void ACalgaryMorning_IsRight_WithWhatTheTimeIsCalledThere()
    {
        var zone = CentreTime.Zone("America/Edmonton");
        var december = new DateTimeOffset(2026, 12, 22, 15, 0, 0, TimeSpan.Zero);
        Assert.Equal("December 22, 2026 at 9:00 AM ABT", DisplayTime.Format(december, zone));
        Assert.Equal("22 décembre 2026 à 9 h 00 (heure de l'Alberta)", Languages.In(Languages.French, () => DisplayTime.Format(december, zone)));
        // Before its clocks stopped, Alberta went back to Mountain Standard Time each winter.
        Assert.Equal("January 5, 2026 at 8:00 AM MST", DisplayTime.Format(new DateTimeOffset(2026, 1, 5, 15, 0, 0, TimeSpan.Zero), zone));
        // On an old machine, the name is right too.
        Assert.Equal("ABT", CentreTime.NameAt(CentreTime.Find("America/Edmonton", OldMachine), december));
    }

    [Theory]
    [InlineData("America/St_Johns", "NST", "NDT", "HNT", "HAT")]
    [InlineData("America/Halifax", "AST", "ADT", "HNA", "HAA")]
    [InlineData("America/Toronto", "EST", "EDT", "HNE", "HAE")]
    [InlineData("America/Atikokan", "EST", "EST", "HNE", "HNE")]
    [InlineData("America/Winnipeg", "CDT", "CDT", "HAC", "HAC")]
    [InlineData("America/Rankin_Inlet", "CST", "CDT", "HNC", "HAC")]
    [InlineData("America/Regina", "CST", "CST", "HNC", "HNC")]
    [InlineData("America/Cambridge_Bay", "MST", "MDT", "HNR", "HAR")]
    [InlineData("America/Inuvik", "NTT", "NTT", "(heure des Territoires du Nord-Ouest)", "(heure des Territoires du Nord-Ouest)")]
    [InlineData("America/Vancouver", "PCT", "PCT", "(heure du Pacifique)", "(heure du Pacifique)")]
    [InlineData("America/Whitehorse", "YST", "YST", "(heure du Yukon)", "(heure du Yukon)")]
    public void TheTimesName_FollowsThePlaceAndTheSeason(string id, string winter, string summer, string winterInFrench, string summerInFrench)
    {
        var zone = CentreTime.Zone(id);
        var (december, july) = (new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2027, 7, 1, 12, 0, 0, TimeSpan.Zero));
        Assert.Equal((winter, summer), (CentreTime.NameAt(zone, december), CentreTime.NameAt(zone, july)));
        Assert.Equal((winterInFrench, summerInFrench),
            Languages.In(Languages.French, () => (CentreTime.NameAt(zone, december), CentreTime.NameAt(zone, july))));
    }

    [Fact]
    public void AZoneOutsideCanada_IsTheMachines_AndAnUnknownOneIsRefused()
    {
        Assert.Equal(TimeZoneInfo.FindSystemTimeZoneById("Europe/London"), CentreTime.Zone("Europe/London"));
        Assert.Null(CentreTime.ZoneOrNull("America/Nowhere"));
        Assert.Throws<TimeZoneNotFoundException>(() => CentreTime.Zone("America/Nowhere"));
    }

    [Fact]
    public void EveryProvince_OffersZonesAlagaKnows_EachOnceAndNamed()
    {
        string[] provinces =
        [
            Provinces.Alberta, Provinces.BritishColumbia, Provinces.Manitoba, Provinces.NewBrunswick, Provinces.NewfoundlandAndLabrador,
            Provinces.NorthwestTerritories, Provinces.NovaScotia, Provinces.Nunavut, Provinces.Ontario, Provinces.PrinceEdwardIsland,
            Provinces.Quebec, Provinces.Saskatchewan, Provinces.Yukon,
        ];
        foreach (var province in provinces)
        {
            var zones = OpeningHours.TimeZonesIn(province);
            Assert.NotEmpty(zones);
            Assert.All(zones, zone => Assert.Contains(zone.Id, CentreTime.Ids));
            Assert.Equal(zones.Count, zones.Select(z => z.Id).Distinct().Count());
            Assert.Equal(zones.Count, zones.Select(z => z.Name).Distinct().Count());
        }
        Assert.Equal(provinces.Order(), OpeningHours.TimeZones.Select(z => z.Province).Distinct().Order());
        Assert.Equal(CentreTime.Ids.Order(), OpeningHours.TimeZones.Select(z => z.Id).Distinct().Order());
    }

    [Fact]
    public void NothingElseInTheApp_AsksTheMachineForAZone()
    {
        // A lookup that skips CentreTime would be an hour out for Calgary on an old server.
        var direct = new Regex(@"TimeZoneInfo\s*\.\s*(TryFindSystemTimeZoneById|FindSystemTimeZoneById|GetSystemTimeZones|ConvertTimeBySystemTimeZoneId|Local)\b");
        var root = Path.GetDirectoryName(FindSolution())!;
        var found = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && Path.GetFileName(f) != "CentreTime.cs")
            .Where(f => direct.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(root, f))
            .ToList();
        Assert.True(found.Count == 0, "Use CentreTime.Zone in:\n" + string.Join("\n", found));
    }

    private static string FindSolution()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Alaga.Server.slnf")))
            {
                return Path.Combine(folder.FullName, "Alaga.Server.slnf");
            }
        }
        throw new InvalidOperationException("The repository wasn't found above the test's folder.");
    }

    /// <summary>
    /// A machine whose time data is from before 2026: the four zones still go back an hour each
    /// November. It knows no Windows names; the other zones are right.
    /// </summary>
    private static TimeZoneInfo? OldMachine(string id)
    {
        if (!CentreTime.Ids.Contains(id))
        {
            return null;
        }
        if (!StoppedIn2026.TryGetValue(id, out var summer))
        {
            return CentreTime.Zone(id);
        }
        var forward = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 2, DayOfWeek.Sunday);
        var back = TimeZoneInfo.TransitionTime.CreateFloatingDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1, DayOfWeek.Sunday);
        return TimeZoneInfo.CreateCustomTimeZone(id, TimeSpan.FromHours(summer - 1), id, id, id,
            [TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2007, 1, 1), DateTime.MaxValue.Date, TimeSpan.FromHours(1), forward, back)]);
    }
}
