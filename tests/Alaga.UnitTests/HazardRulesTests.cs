using Alaga.Data.Entities;
using Alaga.Web.Safety;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 3.5, task 5: a hazard's checks, and when the families are to be told about it
/// (O. Reg. 137/15, s. 24.3(2) and (3), in force January 1, 2027).
/// </summary>
public class HazardRulesTests
{
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static HazardInput Input(string? location = "Outdoor play space, north gate", string? description = "The latch doesn't close on its own.",
        string? steps = "A staff member stands at the gate; the latch is ordered.", bool common = false, DateOnly? foundOn = null) =>
        new(location, description, steps, common, foundOn ?? Today);

    [Fact]
    public void AHazard_NeedsWhereWhatAndSteps_FoundByToday()
    {
        Assert.Empty(HazardRules.Check(Input(), Today));
        Assert.Equal(["Say where it is.", "Say what the hazard is.", "Say what has been or will be done about it."],
            HazardRules.Check(Input(" ", null, ""), Today));
        Assert.Equal(["Give the day it was found."], HazardRules.Check(Input() with { FoundOn = null }, Today));
        Assert.Equal(["It can't have been found in the future."], HazardRules.Check(Input(foundOn: Today.AddDays(1)), Today));
        Assert.Equal(["Keep where it is to 200 characters."], HazardRules.Check(Input(location: new string('x', 201)), Today));
    }

    [Fact]
    public void TheFamilies_AreToldFromJanuary2027_ButNotOfCommonHazards()
    {
        Assert.Equal(HazardNotice.Due, HazardRules.Notice(isCommon: false, told: false, Today));
        Assert.Equal(HazardNotice.Told, HazardRules.Notice(isCommon: false, told: true, Today));
        Assert.Equal(HazardNotice.NotNeeded, HazardRules.Notice(isCommon: true, told: false, Today));
        Assert.Equal(HazardNotice.NotYetRequired, HazardRules.Notice(isCommon: false, told: false, new DateOnly(2026, 12, 31)));
        Assert.Equal(HazardNotice.Due, HazardRules.Notice(isCommon: false, told: false, new DateOnly(2027, 1, 1)));

        Assert.Equal("Tell the families about this hazard and the steps taken (O. Reg. 137/15, s. 24.3(2)).", HazardRules.NoticeText(HazardNotice.Due));
        Assert.Equal("The families were told on January 12, 2027.", HazardRules.NoticeText(HazardNotice.Told, Today));
        Assert.Contains("s. 24.3(3)", HazardRules.NoticeText(HazardNotice.NotNeeded));
        Assert.Contains("required from January 1, 2027", HazardRules.NoticeText(HazardNotice.NotYetRequired));
    }

    [Fact]
    public void TheDraft_SaysWhereWhatAndTheSteps()
    {
        var draft = HazardRules.DraftNotice("Maple Street", "Outdoor play space", "A loose fence board.", "Fenced off; repair booked for Friday.");
        Assert.Equal(
            "We found a hazard at Maple Street.\n\nWhere: Outdoor play space\n\nWhat it is: A loose fence board.\n\n" +
            "What we have done or will do: Fenced off; repair booked for Friday.\n\nPlease speak to the centre's director with any questions.",
            draft);
        Assert.Equal("Hazard at Maple Street: Outdoor play space", HazardRules.Title("Maple Street", "Outdoor play space"));
        Assert.Equal(Announcement.MaxTitleLength, HazardRules.Title("Maple Street", new string('x', 300)).Length);
        Assert.Equal("Families told", HazardRules.StepText(HazardStepKind.FamiliesTold));
    }
}
