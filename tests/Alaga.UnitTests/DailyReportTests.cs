using Alaga.Ratios;
using Alaga.Shared.Reports;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.3, task 1: the shape of each report entry, and a child's report as it stands.</summary>
public class DailyReportTests
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 18, 17, 0, 0, TimeSpan.Zero); // 12:00 in Toronto
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly Guid Maya = Guid.NewGuid();

    private static ReportEntryRecord Entry(ReportEntryKind kind, DateTimeOffset? at = null, Guid? replaces = null) =>
        new(Guid.NewGuid(), Maya, kind, at ?? Noon, at ?? Noon, replaces);

    public static TheoryData<ReportEntryRecord> GoodEntries => new()
    {
        Entry(ReportEntryKind.Meal) with { Meal = MealKind.Lunch, Eaten = AmountEaten.Most, Text = "Pasta" },
        Entry(ReportEntryKind.Meal) with { Meal = MealKind.MorningSnack, Eaten = AmountEaten.None },
        Entry(ReportEntryKind.Drink) with { AmountMl = 120, Text = "milk" },
        Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddHours(-2), EndedAtUtc = Noon.AddMinutes(-30) },
        Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddMinutes(-10) },
        Entry(ReportEntryKind.Diaper) with { Bathroom = BathroomResult.WetAndBowelMovement },
        Entry(ReportEntryKind.Toilet) with { Bathroom = BathroomResult.Tried },
        Entry(ReportEntryKind.Mood) with { Mood = Mood.Happy },
        Entry(ReportEntryKind.Activity) with { Text = "Painting with sponges" },
        Entry(ReportEntryKind.Health) with { TemperatureC = 37.8m },
        Entry(ReportEntryKind.Health) with { Text = "Bumped her knee; ice pack for 5 minutes." },
        Entry(ReportEntryKind.Note) with { Text = "Loved the new books." },
        Entry(ReportEntryKind.SupplyAlert) with { Supply = Supply.Diapers },
        Entry(ReportEntryKind.SupplyAlert) with { Supply = Supply.Other, Text = "sun hat" },
        Entry(ReportEntryKind.Removed, replaces: Guid.NewGuid()),
        // QA BUG-008: a removal may say why (a sleep check's must, which the server checks), and a
        // sleep check's correction says why.
        Entry(ReportEntryKind.Removed, replaces: Guid.NewGuid()) with { Text = "Logged for the wrong child" },
        Entry(ReportEntryKind.SleepCheck) with { Position = SleepPosition.Back },
        Entry(ReportEntryKind.SleepCheck, replaces: Guid.NewGuid()) with { Position = SleepPosition.Side, Text = "Pressed back by mistake" },
    };

    [Theory]
    [MemberData(nameof(GoodEntries))]
    public void EachKind_WithWhatItNeeds_IsAccepted(ReportEntryRecord entry)
    {
        Assert.Null(ReportEntryRules.Check(entry));
    }

    public static TheoryData<ReportEntryRecord, string> BadEntries => new()
    {
        { Entry(ReportEntryKind.Meal) with { Meal = MealKind.Lunch }, "A meal needs which meal it was and how much was eaten." },
        { Entry(ReportEntryKind.Meal) with { Meal = MealKind.Lunch, Eaten = AmountEaten.All, Mood = Mood.Happy }, "A meal entry carries something it doesn't use." },
        { Entry(ReportEntryKind.Drink), "A drink needs how much, in millilitres." },
        { Entry(ReportEntryKind.Drink) with { AmountMl = 2500 }, "A drink is between 1 and 2000 ml." },
        { Entry(ReportEntryKind.Nap), "A nap needs when the child fell asleep." },
        { Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddHours(-1), EndedAtUtc = Noon.AddHours(-2) }, "The child woke before they fell asleep. Check the times." },
        { Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddHours(-8), EndedAtUtc = Noon.AddHours(-1) }, "A nap of more than 6 hours is almost surely a mistyped time. Check the times." },
        { Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddHours(1) }, "A nap can't start later than now." },
        { Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddHours(-1), EndedAtUtc = Noon.AddHours(1) }, "A nap can't end later than now." },
        { Entry(ReportEntryKind.Diaper) with { Bathroom = BathroomResult.Tried }, "A diaper change needs what it found: dry, wet, a bowel movement, or both." },
        { Entry(ReportEntryKind.Toilet) with { Bathroom = BathroomResult.Dry }, "A toilet visit needs what happened: wet, a bowel movement, both, tried, or an accident." },
        { Entry(ReportEntryKind.Mood), "A mood entry needs the mood." },
        { Entry(ReportEntryKind.Activity), "An activity needs what the child did." },
        { Entry(ReportEntryKind.Activity) with { Text = "   " }, "The text is empty." },
        { Entry(ReportEntryKind.Note) with { Text = new string('a', 501) }, "The text is longer than 500 characters." },
        { Entry(ReportEntryKind.Health), "A health entry needs a temperature or a note." },
        { Entry(ReportEntryKind.Health) with { TemperatureC = 47.0m }, "A temperature is between 34.0 and 43.0 °C. Check it was typed right." },
        { Entry(ReportEntryKind.SupplyAlert), "A supply alert needs what to bring." },
        { Entry(ReportEntryKind.SupplyAlert) with { Supply = Supply.Other }, "Say what to bring." },
        { Entry(ReportEntryKind.Removed), "Say which entry to take out." },
        { Entry(ReportEntryKind.Removed, replaces: Guid.NewGuid()) with { Mood = Mood.Happy }, "A removal entry carries something it doesn't use." },
        { Entry(ReportEntryKind.SleepCheck) with { Text = "Snoring" }, "A sleep check entry carries something it doesn't use." },
        { Entry(ReportEntryKind.SleepCheck, replaces: Guid.NewGuid()) with { Position = SleepPosition.Side }, "Say why the sleep check is corrected." },
        { Entry(ReportEntryKind.Note) with { Id = Guid.Empty, Text = "x" }, "The entry has no id." },
    };

    [Theory]
    [MemberData(nameof(BadEntries))]
    public void AnEntryMissingWhatItNeeds_OrCarryingWhatItDoesnt_IsRefused_InWords(ReportEntryRecord entry, string expected)
    {
        Assert.Equal(expected, ReportEntryRules.Check(entry));
    }

    [Fact]
    public void AnEntryCantReplaceItself()
    {
        var id = Guid.NewGuid();
        Assert.Equal("An entry can't replace itself.", ReportEntryRules.Check(new ReportEntryRecord(id, Maya, ReportEntryKind.Note, Noon, Noon, id, Text: "x")));
    }

    [Fact]
    public void TheReport_ShowsEachCorrectionInPlaceOfItsEntry_AndLeavesOutRemovedOnes_InTheOrderThingsHappened()
    {
        var lunch = Entry(ReportEntryKind.Meal, Noon) with { Meal = MealKind.Lunch, Eaten = AmountEaten.Half };
        var nap = Entry(ReportEntryKind.Nap, Noon.AddHours(2)) with { StartedAtUtc = Noon.AddMinutes(40), EndedAtUtc = Noon.AddHours(2) };
        var napCorrected = Entry(ReportEntryKind.Nap, Noon.AddHours(3), nap.Id) with { StartedAtUtc = Noon.AddMinutes(40), EndedAtUtc = Noon.AddMinutes(150) };
        var mood = Entry(ReportEntryKind.Mood, Noon.AddMinutes(30)) with { Mood = Mood.Tired };
        var removeMood = Entry(ReportEntryKind.Removed, Noon.AddHours(3), mood.Id);
        var breakfast = Entry(ReportEntryKind.Meal, Noon.AddHours(-3)) with { Meal = MealKind.Breakfast, Eaten = AmountEaten.All };

        var report = DailyReport.Current([lunch, nap, napCorrected, mood, removeMood, breakfast]);

        // The nap sits where it started (12:40), not where it was recorded.
        Assert.Equal([breakfast.Id, lunch.Id, napCorrected.Id], report.Select(e => e.Id));
    }

    [Fact]
    public void ACorrectionMadeLater_StandsAtTheTimeOfTheEntryItCorrects()
    {
        // Milestone 1.3, task 2: lunch at noon, corrected at 3 pm, is still lunch at noon, before the 1 pm activity.
        var lunch = Entry(ReportEntryKind.Meal, Noon) with { Meal = MealKind.Lunch, Eaten = AmountEaten.Half };
        var painting = Entry(ReportEntryKind.Activity, Noon.AddHours(1)) with { Text = "Painting" };
        var lunchCorrected = Entry(ReportEntryKind.Meal, Noon.AddHours(3), lunch.Id) with { Meal = MealKind.Lunch, Eaten = AmountEaten.All };
        var correctedAgain = Entry(ReportEntryKind.Meal, Noon.AddHours(4), lunchCorrected.Id) with { Meal = MealKind.Lunch, Eaten = AmountEaten.Most };

        var report = DailyReport.Current([painting, lunchCorrected, lunch]);
        Assert.Equal([lunchCorrected.Id, painting.Id], report.Select(e => e.Id));
        Assert.Equal(Noon, report[0].OccurredAtUtc);
        Assert.Equal(AmountEaten.All, report[0].Eaten);

        report = DailyReport.Current([correctedAgain, painting, lunchCorrected, lunch]);
        Assert.Equal([correctedAgain.Id, painting.Id], report.Select(e => e.Id));
        Assert.Equal(Noon, report[0].OccurredAtUtc);

        // Given without the entry it corrects, a correction keeps its own time.
        Assert.Equal(Noon.AddHours(3), Assert.Single(DailyReport.Current([lunchCorrected])).OccurredAtUtc);
    }

    [Fact]
    public void WhenTwoDevicesCorrectTheSameEntry_TheLaterCorrectionStands_AndARemovalAlwaysDoes()
    {
        var nap = Entry(ReportEntryKind.Nap, Noon) with { StartedAtUtc = Noon.AddHours(-1) };
        var first = Entry(ReportEntryKind.Nap, Noon.AddMinutes(10), nap.Id) with { StartedAtUtc = Noon.AddHours(-1), EndedAtUtc = Noon.AddMinutes(5) };
        var second = Entry(ReportEntryKind.Nap, Noon.AddMinutes(20), nap.Id) with { StartedAtUtc = Noon.AddHours(-1), EndedAtUtc = Noon.AddMinutes(15) };

        Assert.Equal([second.Id], DailyReport.Current([second, nap, first]).Select(e => e.Id));

        var removal = Entry(ReportEntryKind.Removed, Noon.AddMinutes(15), nap.Id);
        Assert.Empty(DailyReport.Current([nap, first, second, removal]));

        // A correction of a correction stands in place of both.
        var third = Entry(ReportEntryKind.Nap, Noon.AddMinutes(30), second.Id) with { StartedAtUtc = Noon.AddHours(-1), EndedAtUtc = Noon.AddMinutes(25) };
        Assert.Equal([third.Id], DailyReport.Current([nap, first, second, third]).Select(e => e.Id));
    }

    public static TheoryData<ReportEntryRecord, string> Words => new()
    {
        { Entry(ReportEntryKind.Meal) with { Meal = MealKind.Lunch, Eaten = AmountEaten.Most, Text = "Pasta" }, "Lunch: Pasta. Ate most." },
        { Entry(ReportEntryKind.Meal) with { Meal = MealKind.AfternoonSnack, Eaten = AmountEaten.Little }, "Afternoon snack. Ate a little." },
        { Entry(ReportEntryKind.Drink) with { AmountMl = 120, Text = "milk" }, "Drank 120 ml of milk." },
        { Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddMinutes(45), EndedAtUtc = Noon.AddMinutes(135) }, "Napped 12:45 PM to 2:15 PM (1 h 30 min)." },
        { Entry(ReportEntryKind.Nap) with { StartedAtUtc = Noon.AddMinutes(-40) }, "Asleep since 11:20 AM." },
        { Entry(ReportEntryKind.Diaper) with { Bathroom = BathroomResult.WetAndBowelMovement }, "Diaper: wet and bowel movement." },
        { Entry(ReportEntryKind.Toilet) with { Bathroom = BathroomResult.Tried }, "Toilet: tried." },
        { Entry(ReportEntryKind.Mood) with { Mood = Mood.Happy }, "Mood: happy." },
        { Entry(ReportEntryKind.Activity) with { Text = "Painting with sponges" }, "Activity: Painting with sponges" },
        { Entry(ReportEntryKind.Health) with { TemperatureC = 37.8m, Text = "Warm after outdoor play." }, "Temperature 37.8 °C. Warm after outdoor play." },
        { Entry(ReportEntryKind.Note) with { Text = "Loved the new books." }, "Loved the new books." },
        { Entry(ReportEntryKind.SupplyAlert) with { Supply = Supply.Diapers }, "Please bring diapers." },
        { Entry(ReportEntryKind.SupplyAlert) with { Supply = Supply.Clothes, Text = "Spare socks too." }, "Please bring a change of clothes. Spare socks too." },
        { Entry(ReportEntryKind.SupplyAlert) with { Supply = Supply.Other, Text = "a sun hat" }, "Please bring a sun hat." },
    };

    [Theory]
    [MemberData(nameof(Words))]
    public void EachEntry_ReadsAsASentence_InTheCentresTime(ReportEntryRecord entry, string expected)
    {
        Assert.Equal(expected, ReportWords.Describe(entry, Ontario));
    }

    [Theory]
    [InlineData(45, "45 min")]
    [InlineData(60, "1 h")]
    [InlineData(95, "1 h 35 min")]
    public void ALength_ReadsInHoursAndMinutes(int minutes, string expected)
    {
        Assert.Equal(expected, ReportWords.Length(TimeSpan.FromMinutes(minutes)));
    }
}
