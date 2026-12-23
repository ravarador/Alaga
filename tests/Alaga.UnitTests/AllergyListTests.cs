using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Children;
using Alaga.Shared.Classroom;
using Alaga.Web.Auditing;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Localization;
using Alaga.Web.Menus;
using Alaga.Web.Printing;
using Alaga.Web.Setup;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>
/// Gaps in the plan, task 10: the list of allergies and food restrictions a centre puts up, and its menu on
/// paper. Who is on the list, when the one on the wall is out of date, what is printed, what the tablet has
/// of it, and the audit log's words.
/// </summary>
public class AllergyListTests
{
    private static readonly DateOnly Today = new(2027, 1, 4);
    private static readonly DateTimeOffset Made = new(2027, 1, 4, 15, 5, 0, TimeSpan.Zero); // 10:05 in Toronto
    private static readonly Guid MayaId = Guid.NewGuid();
    private static readonly Guid LeoId = Guid.NewGuid();

    private static readonly ListedAllergy Peanuts = new("Peanuts", IsSevere: true);
    private static readonly ListedAllergy Eggs = new("Eggs", IsSevere: false);
    private static readonly ListedAllergy NoPork = new("No pork", IsSevere: false, IsRestriction: true);

    private static AllergyListChild Maya(params ListedAllergy[] items) => new(MayaId, "Maya Santos", "Busy Bees", null, items.Length == 0 ? [Peanuts, NoPork] : items);

    private static readonly AllergyListChild Leo = new(LeoId, "Leo Okafor", "Tiny Steps", null, [Eggs]);

    private static AllergyListPosted Posted(params AllergyListChild[] children) => new(Made.AddDays(-14), "Olivia Chen", children.Length, AllergyListRules.Fingerprint(children));

    private static AllergyListView View(IReadOnlyList<AllergyListChild> children, AllergyListPosted? posted = null, string province = Provinces.Ontario) =>
        new(Guid.NewGuid(), "Sunrise Main Street", province, "America/Toronto", children, posted, []);

    [Fact]
    public void OnlyOntarioAsksForTheList_AndAChildIsOnItAWeekBeforeTheyStart()
    {
        Assert.Equal([Provinces.Ontario], Provinces.All.Where(AllergyListRules.IsRequired));

        Assert.True(AllergyListRules.IsListed(null, Today));
        Assert.True(AllergyListRules.IsListed(Today.AddYears(-1), Today));
        Assert.True(AllergyListRules.IsListed(Today.AddDays(7), Today));
        Assert.False(AllergyListRules.IsListed(Today.AddDays(8), Today));
    }

    [Fact]
    public void TwoListsWithTheSameFingerprint_SayTheSame()
    {
        var list = AllergyListRules.Fingerprint([Maya(), Leo]);

        Assert.Equal(64, list.Length);
        // The order of the children and of what they have, and a first day to come, change nothing.
        Assert.Equal(list, AllergyListRules.Fingerprint([Leo, Maya(NoPork, Peanuts)]));
        Assert.Equal(list, AllergyListRules.Fingerprint([Maya() with { StartsOn = Today.AddDays(3) }, Leo]));
        Assert.Equal(list, Languages.In("fr", () => AllergyListRules.Fingerprint([Maya(), Leo])));

        // Anything the list says does.
        AllergyListChild[][] others =
        [
            [Maya()],
            [Maya(Peanuts), Leo],
            [Maya(Peanuts with { IsSevere = false }, NoPork), Leo],
            [Maya(Peanuts, NoPork with { IsRestriction = false }), Leo],
            [Maya(Peanuts, NoPork with { Name = "No beef" }), Leo],
            [Maya() with { Name = "Maddie Santos" }, Leo],
            [Maya() with { RoomName = "Tiny Steps" }, Leo],
            [Maya() with { RoomName = null }, Leo],
            [Maya() with { ChildId = Guid.NewGuid() }, Leo],
            [],
        ];
        Assert.Equal(others.Length + 1, others.Select(AllergyListRules.Fingerprint).Append(list).Distinct().Count());
    }

    [Fact]
    public void TheListOnTheWall_IsUpToDate_UntilSomethingOnItChanges()
    {
        static AllergyListStanding Standing(AllergyListPosted? last, params AllergyListChild[] now) => View(now, last).Standing;

        Assert.Equal(AllergyListStanding.NothingToPutUp, Standing(null));
        Assert.Equal(AllergyListStanding.NotUp, Standing(null, Maya(), Leo));
        Assert.Equal(AllergyListStanding.UpToDate, Standing(Posted(Maya(), Leo), Maya(), Leo));
        Assert.Equal(AllergyListStanding.Changed, Standing(Posted(Maya(), Leo), Maya(Peanuts, NoPork, Eggs), Leo));
        Assert.Equal(AllergyListStanding.Changed, Standing(Posted(Maya(), Leo), Leo));
        Assert.Equal(AllergyListStanding.ToTakeDown, Standing(Posted(Maya(), Leo)));
        // Taken down: nothing is up, and there is nothing to put up until a child has an allergy again.
        Assert.Equal(AllergyListStanding.NothingToPutUp, Standing(Posted()));
        Assert.Equal(AllergyListStanding.NotUp, Standing(Posted(), Leo));

        Assert.Equal(
            [AllergyListStanding.NotUp, AllergyListStanding.Changed, AllergyListStanding.ToTakeDown],
            Enum.GetValues<AllergyListStanding>().Where(AllergyListRules.IsToDo));
    }

    [Fact]
    public void WhereNoRuleAsksForIt_ACentreHearsOnlyAboutAListItPutUp()
    {
        Assert.True(View([Leo]).IsToDo);
        Assert.False(View([Leo], province: Provinces.Alberta).IsToDo);
        Assert.False(View([Leo], Posted(Leo), Provinces.Alberta).IsToDo);
        Assert.True(View([Maya()], Posted(Leo), Provinces.Alberta).IsToDo);
        Assert.True(View([], Posted(Leo), Provinces.Alberta).IsToDo);
    }

    [Fact]
    public void ThePage_SaysWhereTheListStands_InBothLanguages()
    {
        Assert.Equal("No child has an allergy or a food restriction on file, so there is no list to put up.", View([]).StandingText);
        Assert.Equal("Nobody has said yet that the list is up.", View([Leo]).StandingText);
        Assert.Equal("Olivia Chen put it up on December 21, 2026. Nothing on it has changed since.", View([Leo], Posted(Leo)).StandingText);
        Assert.Equal("The list has changed since Olivia Chen put it up on December 21, 2026. Print it again and replace every copy.", View([Maya()], Posted(Leo)).StandingText);
        Assert.Equal("No child has an allergy or a food restriction on file any more. Take down every copy of the list from December 21, 2026.", View([], Posted(Leo)).StandingText);

        Assert.Equal(["Allergy: Peanuts (severe)", "Dietary need: No pork"], Maya().Items.Select(AllergyListWords.Describe));
        Assert.Equal("Starts January 7", AllergyListWords.Starts(Leo with { StartsOn = new(2027, 1, 7) })?[..16]);
        Assert.Null(AllergyListWords.Starts(Leo));

        Languages.In("fr", () =>
        {
            Assert.Equal(["Allergie : Peanuts (grave)", "Besoin alimentaire : No pork"], Maya().Items.Select(AllergyListWords.Describe));
            Assert.Contains("21 décembre 2026", View([Leo], Posted(Leo)).StandingText, StringComparison.Ordinal);
            return true;
        });
    }

    private static string TextOf(PaperPage page) => string.Join(" ", page.Pieces.Select(p => p.Text));

    [Fact]
    public void ThePrintedList_HasTheWholeCentre_RoomByRoom_WithSevereAllergiesInBold()
    {
        var starting = new AllergyListChild(Guid.NewGuid(), "Nia Bello", null, new(2027, 1, 7), [Eggs]);
        var list = View([Maya(), Leo, starting]);

        var page = Assert.Single(AllergyListPdfMaker.Pages(list, Made));

        Assert.Equal(
            "Allergies and food restrictions Sunrise Main Street. The whole centre is on this list, because children change rooms. "
            + "Busy Bees Maya Santos Allergy: Peanuts (severe) Dietary need: No pork "
            + "Tiny Steps Leo Okafor Allergy: Eggs "
            + "No room yet Nia Bello Allergy: Eggs Starts January 7, 2027 "
            + "Sunrise Main Street, page 1 of 1. Made January 4, 2027 at 10:05 AM EST.",
            string.Join(" ", page.Pieces.Where(p => p.Text.Length > 0).Select(p => p.Text)));
        Assert.Equal(["Allergy: Peanuts (severe)"], page.Pieces.Where(p => p.X > Paper.Margin && p.Look == Look.Heading && p.Text.Length > 0).Select(p => p.Text));

        using var document = PdfDocument.Open(AllergyListPdfMaker.Make(list, Made));
        Assert.Equal("Allergies and food restrictions", document.Information.Title);
        Assert.Contains("Maya", document.GetPage(1).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public void ALongList_GoesOverPages_KeepsEachChildTogether_AndFitsThePaper(string language)
    {
        var children = Enumerable.Range(1, 60)
            .Select(i => new AllergyListChild(
                Guid.NewGuid(), $"Child{i:00} Bartholomew-Montgomery", i <= 30 ? "Busy Bees" : "Tiny Steps", null,
                [Peanuts, new ListedAllergy($"Tree nuts and anything made in a kitchen that has them mark{i:00}", false), NoPork]))
            .ToList();

        Languages.In(language, () =>
        {
            var pages = AllergyListPdfMaker.Pages(View(children), Made);

            Assert.True(pages.Count > 3);
            foreach (var page in pages)
            {
                Assert.All(page.Pieces, p => Assert.InRange(p.Y, Paper.Margin, Paper.PageHeight - Paper.Margin + 10));
            }
            // Each child is on one page, with what they are allergic to.
            for (var i = 1; i <= 60; i++)
            {
                var withName = Assert.Single(pages, p => TextOf(p).Contains($"Child{i:00}", StringComparison.Ordinal));
                Assert.Contains($"mark{i:00}", TextOf(withName), StringComparison.Ordinal);
            }
            return true;
        });
    }

    [Fact]
    public void ThePrintedMenu_HasAPageForEachWeek_WithEveryMealAndClosedDay()
    {
        var monday = new DateOnly(2026, 12, 28);
        var room = Guid.NewGuid();
        var calendar = new CentreCalendar([new CalendarEntry(Guid.NewGuid(), CalendarKind.Closed, new(2027, 1, 1), new(2027, 1, 1), "New Year's Day")]);
        var centreId = Guid.NewGuid();
        var thisWeek = new MenuWeek(
            centreId, monday,
            [new(monday, MealKind.Lunch, "Lentil soup"), new(monday, MealKind.MorningSnack, "Apple slices"), new(monday.AddDays(5), MealKind.Lunch, "Saturday pancakes")],
            calendar, [(room, "Busy Bees")]);
        var nextWeek = new MenuWeek(centreId, monday.AddDays(7), [new(monday.AddDays(8), MealKind.Lunch, "Rice and beans")], CentreCalendar.Empty, [(room, "Busy Bees")]);

        var pages = MenuPdfMaker.Pages(new MenuToPutUp("Sunrise Main Street", "America/Toronto", [thisWeek, nextWeek]), Made);

        Assert.Equal(2, pages.Count);
        static string Read(PaperPage page) => string.Join(" ", page.Pieces.Where(p => p.Text.Length > 0 && p.Look != Look.Small).Select(p => p.Text));
        Assert.Equal(
            "Menu for the week of December 28, 2026 Sunrise Main Street "
            + "Monday, Dec 28 Morning snack: Apple slices Lunch: Lentil soup "
            + "Tuesday, Dec 29 Nothing on the menu yet Wednesday, Dec 30 Nothing on the menu yet Thursday, Dec 31 Nothing on the menu yet "
            + "Friday, Jan 1 Closed: New Year's Day "
            + "Saturday, Jan 2 Lunch: Saturday pancakes",
            Read(pages[0]));
        Assert.Equal(
            "Menu for the week of January 4, 2027 Sunrise Main Street "
            + "Monday, Jan 4 Nothing on the menu yet Tuesday, Jan 5 Lunch: Rice and beans "
            + "Wednesday, Jan 6 Nothing on the menu yet Thursday, Jan 7 Nothing on the menu yet Friday, Jan 8 Nothing on the menu yet",
            Read(pages[1]));

        using var document = PdfDocument.Open(MenuPdfMaker.Make(new MenuToPutUp("Sunrise Main Street", "America/Toronto", [thisWeek, nextWeek]), Made));
        Assert.Equal(2, document.NumberOfPages);
        Assert.Equal("Menu for the week of December 28, 2026", document.Information.Title);
    }

    [Fact]
    public void WhatTheProvinceAsksAboutMenus_IsSaidOnlyWhereItWasRead()
    {
        Assert.Contains("O. Reg. 137/15, s. 43(1)", ProvinceTexts.PostedMenus(Provinces.Ontario), StringComparison.Ordinal);
        Assert.Contains("Alberta's licensing handbook", ProvinceTexts.PostedMenus(Provinces.Alberta), StringComparison.Ordinal);
        Assert.All(Provinces.All.Where(p => p is not (Provinces.Ontario or Provinces.Alberta)), p => Assert.Null(ProvinceTexts.PostedMenus(p)));
    }

    private static readonly ClassroomRoom BusyBees = new(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15);
    private static readonly ClassroomRoom TinySteps = new(Guid.NewGuid(), "Tiny Steps", AgeGroup.Infant, 10);

    private static ClassroomDay Day(params ClassroomChild[] children) => new(
        Guid.NewGuid(), "Sunrise Main Street", Today, "America/Toronto", new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)),
        [BusyBees, TinySteps], children, [], GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015), null, []);

    private static ClassroomChild Child(string name, Guid? room, params HealthBadge[] badges) => new(Guid.NewGuid(), name, room, new(2024, 5, 1), badges);

    [Fact]
    public void TheTabletsList_StartsWithItsOwnRoom_AndLeavesMedicalConditionsOut()
    {
        var asthma = new HealthBadge("Asthma", false, "Medical condition", IsMedical: true);
        var day = Day(
            Child("Ava Lee", BusyBees.Id, new("Eggs", false, "Allergy"), asthma, new("Peanuts", true, "Allergy")),
            Child("Ben Roy", TinySteps.Id, new HealthBadge("No pork", false, "Dietary need")),
            Child("Cal Ito", BusyBees.Id, asthma),
            Child("Dee Fox", null, new HealthBadge("Milk", false, "Allergy")),
            // A room that isn't there any more counts as none.
            Child("Eli Noor", Guid.NewGuid(), new HealthBadge("Soy", false, "Allergy")),
            Child("Flo Kim", BusyBees.Id));
        static string[] Read(IReadOnlyList<AllergyGroup> groups) =>
            [.. groups.Select(g => $"{g.RoomName}: {string.Join("; ", g.Children.Select(c => $"{c.Name}, {string.Join(", ", c.Badges.Select(AllergyGroup.Describe))}"))}")];

        Assert.Equal(
            [
                "Busy Bees: Ava Lee, Allergy: Peanuts (severe), Allergy: Eggs",
                "Tiny Steps: Ben Roy, Dietary need: No pork",
                "No room yet: Dee Fox, Allergy: Milk; Eli Noor, Allergy: Soy",
            ],
            Read(AllergyGroup.Of(day)));
        Assert.Equal(["Tiny Steps", "Busy Bees", "No room yet"], AllergyGroup.Of(day, TinySteps.Id).Select(g => g.RoomName));
        Assert.Empty(AllergyGroup.Of(Day(Child("Cal Ito", BusyBees.Id, asthma), Child("Flo Kim", BusyBees.Id))));
    }

    [Fact]
    public void TheAuditLog_SaysThatTheListWasPutUpOrTakenDown_AndByWhom()
    {
        var up = AuditWords.Describe("AllergyListPosting", AuditAction.Added,
            """{"PostedAtUtc":{"new":"2027-01-04T15:05:00.0000000+00:00"},"PostedByName":{"new":"Olivia Chen"},"Children":{"new":"4"},"Fingerprint":{"new":"ab"}}""", null);
        Assert.Equal("Allergy list put up", up.Summary);
        Assert.Equal(["4 children are on it", "By: Olivia Chen"], up.Details);
        Assert.Equal(["1 child is on it"], AuditWords.Describe("AllergyListPosting", AuditAction.Added, """{"Children":{"new":"1"}}""", null).Details);

        var down = AuditWords.Describe("AllergyListPosting", AuditAction.Added, """{"PostedByName":{"new":"Olivia Chen"},"Children":{"new":"0"}}""", null);
        Assert.Equal("Allergy list taken down: no child is on it any more", down.Summary);
        Assert.Equal(["By: Olivia Chen"], down.Details);
    }
}
