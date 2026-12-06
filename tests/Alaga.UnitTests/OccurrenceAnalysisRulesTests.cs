using Alaga.Data.Entities;
using Alaga.Web.Incidents;
using Alaga.Web.Safety;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.5, task 6: a year's serious occurrences counted, what repeats, and the document for the program adviser.</summary>
public class OccurrenceAnalysisRulesTests
{
    private static AnalysedOccurrence Occurrence(
        SeriousOccurrenceCategory category, string? subcategory, DateOnly on, TimeOnly at, double? reportedAfterHours, params string[] updates)
    {
        var aware = new DateTimeOffset(on.ToDateTime(at), TimeSpan.Zero);
        return new(Guid.NewGuid(), category, subcategory, on, at, aware, reportedAfterHours is { } hours ? aware.AddHours(hours) : null,
            "What happened.", "What was done.", updates);
    }

    private static readonly IReadOnlyList<AnalysedOccurrence> Year =
    [
        Occurrence(SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing child, found", new DateOnly(2026, 3, 3), new TimeOnly(10, 15), 2, "Gate latch replaced."),
        Occurrence(SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing child, found", new DateOnly(2026, 3, 20), new TimeOnly(10, 40), 30),
        Occurrence(SeriousOccurrenceCategory.UnplannedDisruption, "Fire", new DateOnly(2026, 6, 5), new TimeOnly(14, 0), null),
    ];

    [Fact]
    public void AYear_IsCountedByCategoryMonthTimeAndReporting()
    {
        var summary = OccurrenceAnalysisRules.Summarise(Year);

        Assert.Equal(3, summary.Total);
        Assert.Equal([0, 0, 0, 2, 1], summary.ByCategory.Select(c => c.Count));
        Assert.Equal("Category 4: Missing or temporarily unsupervised child", summary.ByCategory[3].Label);
        Assert.Equal(
            [("Category 4: Missing or temporarily unsupervised child (Missing child, found)", 2), ("Category 5: Unplanned disruption of service (Fire)", 1)],
            summary.BySubcategory.Select(c => (c.Label, c.Count)));
        Assert.Equal(12, summary.ByMonth.Count);
        Assert.Equal(("March", 2), (summary.ByMonth[2].Label, summary.ByMonth[2].Count));
        Assert.Equal([0, 2, 1, 0], summary.ByTimeOfDay.Select(t => t.Count));
        Assert.Equal((1, 1, 1), (summary.ReportedInTime, summary.ReportedLate, summary.NotReported));
    }

    [Fact]
    public void WhatRepeats_IsNamed()
    {
        Assert.Equal(
            [
                "2 of the same kind: Category 4: Missing or temporarily unsupervised child (Missing child, found).",
                "2 in March.",
                "2 of 3 happened between 9 AM and noon.",
                "1 was reported to the ministry after the 24 hours.",
                "1 has no ministry report recorded.",
            ],
            OccurrenceAnalysisRules.Summarise(Year).Patterns);
        Assert.Empty(OccurrenceAnalysisRules.Summarise([Year[0]]).Patterns);
        Assert.Equal(0, OccurrenceAnalysisRules.Summarise([]).Total);
        Assert.Equal("Reported within the 24 hours", OccurrenceAnalysisRules.Reporting(Year[0]));
        Assert.Equal("Reported after the 24 hours", OccurrenceAnalysisRules.Reporting(Year[1]));
        Assert.Equal("No ministry report recorded", OccurrenceAnalysisRules.Reporting(Year[2]));
    }

    [Fact]
    public void TheAnalysis_NeedsPatternsAndActions()
    {
        Assert.Empty(OccurrenceAnalysisRules.Check(new AnalysisInput("Two children left by the side gate.", "New latch; gate checks at transitions.")));
        Assert.Equal(["Write the patterns you see, or that there are none.", "Write what will be done, or that nothing more is needed."],
            OccurrenceAnalysisRules.Check(new AnalysisInput(" ", null)));
        Assert.Equal(["Keep the patterns to 4,000 characters."], OccurrenceAnalysisRules.Check(new AnalysisInput(new string('x', 4001), "Fine.")));
    }

    [Fact]
    public void TheDocument_HasTheNumbers_TheAnalysis_AndEachOccurrence()
    {
        var analysis = new YearAnalysis(Guid.NewGuid(), "Maple Street", "America/Toronto", 2026, Year, OccurrenceAnalysisRules.Summarise(Year),
            new AnalysisRow(Guid.NewGuid(), "Two children left by the side gate.", "New latch; gate checks at transitions.", DateTimeOffset.UtcNow, "Dana Director"), []);
        var parts = OccurrenceAnalysisRules.Parts(analysis);

        Assert.Equal((IncidentPdfMaker.Style.Title, "Serious occurrences in 2026: yearly analysis"), parts[0]);
        Assert.Equal((IncidentPdfMaker.Style.Subtitle, "Maple Street"), parts[1]);
        var text = string.Join("\n", parts.Select(p => p.Text));
        Assert.Contains("3 serious occurrences.", text);
        Assert.Contains("March: 2", text);
        Assert.DoesNotContain("April: 0", text);
        Assert.Contains("Within the 24 hours: 1\nAfter the 24 hours: 1\nNo report recorded: 1", text);
        Assert.Contains("Two children left by the side gate.", text);
        Assert.Contains("New latch; gate checks at transitions.", text);
        Assert.Contains("Tuesday, March 3, 2026: Category 4: Missing or temporarily unsupervised child (Missing child, found)", text);
        Assert.Contains("Updates: Gate latch replaced.", text);
        Assert.StartsWith("Analysis by Dana Director", parts[^1].Text);

        // The PDF itself is made.
        var pdf = IncidentPdfMaker.Make(parts, "Serious occurrences in 2026", "Maple Street", DateTimeOffset.UtcNow, "Maple Street, serious occurrences in 2026");
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
