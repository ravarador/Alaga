using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Shared.Observations;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.1, task 1: what an observation needs, and how its foundations are written.</summary>
public sealed class ObservationRulesTests
{
    private static readonly DateOnly Today = new(2027, 9, 15);

    [Fact]
    public void AnObservationWithADayTextAndAFoundation_IsFine() =>
        Assert.Empty(ObservationRules.Check(Today, "Built a tower of six blocks and counted them.", LearningFoundation.Engagement, Today, Provinces.Ontario));

    [Fact]
    public void EachProblem_IsNamed_InTheFormsOrder()
    {
        Assert.Equal(["Choose the day you saw it.", "Write what you saw.", "Choose at least one foundation it shows."],
            ObservationRules.Check(null, " ", LearningFoundation.None, Today, Provinces.Ontario));
        Assert.Equal(["The day can't be in the future.", $"What you saw can be at most {Observation.MaxTextLength} characters."],
            ObservationRules.Check(Today.AddDays(1), new string('a', Observation.MaxTextLength + 1), LearningFoundation.Belonging, Today, Provinces.Ontario));
        Assert.Equal(["Choose at least one foundation it shows."], ObservationRules.Check(Today, "Text", (LearningFoundation)16, Today, Provinces.Ontario));
    }

    [Fact]
    public void TheFoundations_AreWrittenInTheDocumentsOrder()
    {
        Assert.Equal(["Belonging", "Well-being", "Engagement", "Expression"], ObservationRules.OntarioFoundations.Select(ObservationRules.Describe));
        Assert.Equal("Belonging, Expression", ObservationRules.List(LearningFoundation.Expression | LearningFoundation.Belonging));
        Assert.Equal("Belonging, Well-being, Engagement, Expression", ObservationRules.List((LearningFoundation)15));
    }

    [Fact]
    public void APortfolio_CountsEachFoundation_AndWhatIsShared()
    {
        // Milestone 3.1, task 3: an observation counts once for each foundation it shows.
        Assert.Equal("3 observations: Belonging 2, Well-being 0, Engagement 1, Expression 1. 1 shared with the family.",
            ObservationRules.Summary([LearningFoundation.Belonging, LearningFoundation.Belonging | LearningFoundation.Engagement, LearningFoundation.Expression], 1, Provinces.Ontario));
        Assert.Equal("1 observation: Belonging 0, Well-being 1, Engagement 0, Expression 0. 0 shared with the family.",
            ObservationRules.Summary([LearningFoundation.WellBeing], 0, Provinces.Ontario));
        Assert.Equal("December 2026", ObservationRules.Month(new DateOnly(2026, 12, 6)));
    }

    [Fact]
    public void TheTabletsLongestText_IsTheDatabases()
    {
        // The tablet's rules live where the app can use them, apart from the data model.
        Assert.Equal(Observation.MaxTextLength, ObservationRules.MaxTextLength);
    }

    [Fact]
    public void TheLog_SaysWhatWasLoggedAndShared()
    {
        var (summary, details) = AuditWords.Describe("Observation", AuditAction.Added,
            """{"Foundations":{"new":"5"},"SharedWithFamily":{"new":"true"}}""", null);
        Assert.Equal("Observation logged", summary);
        Assert.Equal(["Foundations: Belonging, Engagement", "Shared with the family"], details);
        Assert.Equal("Observation no longer shared with the family",
            AuditWords.Describe("Observation", AuditAction.Modified, """{"SharedWithFamily":{"old":"true","new":"false"}}""", null).Summary);
        Assert.Equal("Observation of: Maya Santos",
            AuditWords.Describe("ObservationChild", AuditAction.Added, """{"ChildId":{"new":"3f0c7a52-9d8e-4b8a-9a43-2b6f0e3c1d11"}}""", "Maya Santos").Summary);
    }
}
