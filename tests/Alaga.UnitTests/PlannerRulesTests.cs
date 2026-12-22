using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Planner;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.2, task 1: what a planned activity needs, a week's days, and the audit log's words.</summary>
public sealed class PlannerRulesTests
{
    private static readonly DateOnly Wednesday = new(2027, 9, 15);

    [Fact]
    public void AnActivity_NeedsAWeekdayFromTodayOn_AndAName()
    {
        Assert.Empty(PlannerRules.Check(new PlannedActivityInput(Wednesday, "Leaf rubbings", null, LearningFoundation.None), Wednesday, Provinces.Ontario));
        Assert.Empty(PlannerRules.Check(new PlannedActivityInput(Wednesday.AddDays(5), "Leaf rubbings", "With crayons", LearningFoundation.Expression), Wednesday, Provinces.Ontario));
        Assert.Equal(["Choose the day.", "Give the activity a name."],
            PlannerRules.Check(new PlannedActivityInput(null, " ", null, LearningFoundation.None), Wednesday, Provinces.Ontario));
        Assert.Equal(["That day has passed: plan from today on."],
            PlannerRules.Check(new PlannedActivityInput(Wednesday.AddDays(-1), "Leaf rubbings", null, LearningFoundation.None), Wednesday, Provinces.Ontario));
        Assert.Equal(["Choose a weekday."],
            PlannerRules.Check(new PlannedActivityInput(Wednesday.AddDays(3), "Leaf rubbings", null, LearningFoundation.None), Wednesday, Provinces.Ontario));
        Assert.Equal([$"The name can be at most {PlannedActivity.MaxTitleLength} characters.", $"The description can be at most {PlannedActivity.MaxDescriptionLength} characters.", "Choose foundations from the list."],
            PlannerRules.Check(new PlannedActivityInput(Wednesday, new string('a', PlannedActivity.MaxTitleLength + 1), new string('b', PlannedActivity.MaxDescriptionLength + 1), (LearningFoundation)16), Wednesday, Provinces.Ontario));
    }

    [Fact]
    public void AWeek_StartsOnMonday()
    {
        Assert.Equal(new DateOnly(2027, 9, 13), PlannerRules.MondayOf(Wednesday));
        Assert.Equal(new DateOnly(2027, 9, 13), PlannerRules.MondayOf(new DateOnly(2027, 9, 13)));
        Assert.Equal(new DateOnly(2027, 9, 13), PlannerRules.MondayOf(new DateOnly(2027, 9, 19)));
        Assert.Equal("Week of Monday, September 13", PlannerRules.WeekOf(new DateOnly(2027, 9, 13)));
    }

    [Fact]
    public void TheLog_SaysWhatWasPlanned_AndTakenOff()
    {
        var (added, addedDetails) = AuditWords.Describe("PlannedActivity", AuditAction.Added,
            """{"Title":{"new":"Leaf rubbings"},"Day":{"new":"2027-09-15"},"Foundations":{"new":"12"}}""", null);
        Assert.Equal("Activity planned: Leaf rubbings", added);
        Assert.Equal(["Day: Wednesday, September 15", "Foundations: Engagement, Expression"], addedDetails);
        var (removed, removedDetails) = AuditWords.Describe("PlannedActivity", AuditAction.Deleted,
            """{"Title":{"old":"Leaf rubbings"},"Day":{"old":"2027-09-15"},"Foundations":{"old":"0"}}""", null);
        Assert.Equal("Activity taken off the plan: Leaf rubbings", removed);
        Assert.Equal(["Day: Wednesday, September 15"], removedDetails);
    }
}
