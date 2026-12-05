using Alaga.Ratios;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.6, task 1: the shape of an incident report, the same on the tablet and the server.</summary>
public class IncidentRulesTests
{
    private static readonly IncidentRecord Fall = new(
        Guid.NewGuid(), Guid.NewGuid(), new DateTimeOffset(2026, 12, 7, 10, 15, 0, TimeSpan.FromHours(-5)),
        "Playground", "Fell off the slide.", "Scraped palm", "Washed and covered", "The director");

    [Fact]
    public void Tidy_TrimsTheText_TakesOutEmptyOptionalParts_AndKeepsTheTimeInUtc()
    {
        var tidied = IncidentRules.Tidy(Fall with
        {
            Location = "  Playground ", WhatHappened = " Fell. \n", Injury = "   ", FirstAid = "", WhoWasTold = " Sam ",
        });
        Assert.Equal(("Playground", "Fell.", null, null, "Sam"), (tidied.Location, tidied.WhatHappened, tidied.Injury, tidied.FirstAid, tidied.WhoWasTold));
        Assert.Equal(TimeSpan.Zero, tidied.OccurredAtUtc.Offset);
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 15, 15, 0, TimeSpan.Zero), tidied.OccurredAtUtc);
        Assert.Null(IncidentRules.Check(tidied));
    }

    [Theory]
    [InlineData("", "Fell.", null, null, null, "Say where it happened.")]
    [InlineData("Gym", "  ", null, null, null, "Say what happened.")]
    [InlineData("Gym", "Fell.", "Bumped knee", null, null, "Say what first aid was given for the injury, or write that none was needed.")]
    [InlineData("Gym", "Fell.", "Bumped knee", " ", null, "Say what first aid was given for the injury, or write that none was needed.")]
    [InlineData("Gym", "Fell.", null, null, null, null)]
    [InlineData("Gym", "Fell.", null, "Checked her over; no first aid needed", null, null)]
    [InlineData("Gym", "Fell.", "Bumped knee", "None needed", "The director", null)]
    public void Check_AsksForWhereWhatAndTheFirstAidAnInjuryHad(
        string location, string what, string? injury, string? firstAid, string? told, string? problem) =>
        Assert.Equal(problem, IncidentRules.Check(new IncidentRecord(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, location, what, injury, firstAid, told)));

    [Fact]
    public void Check_RefusesTextLongerThanTheLimits_AndAReportWithNoId()
    {
        Assert.Null(IncidentRules.Check(Fall with { Location = new string('a', IncidentRules.MaxLocationLength) }));
        Assert.Equal("Where it happened is longer than 200 characters.",
            IncidentRules.Check(Fall with { Location = new string('a', IncidentRules.MaxLocationLength + 1) }));
        Assert.Null(IncidentRules.Check(Fall with { WhatHappened = new string('a', IncidentRules.MaxTextLength) }));
        foreach (var tooLong in new[]
        {
            Fall with { WhatHappened = new string('a', IncidentRules.MaxTextLength + 1) },
            Fall with { Injury = new string('a', IncidentRules.MaxTextLength + 1) },
            Fall with { FirstAid = new string('a', IncidentRules.MaxTextLength + 1) },
        })
        {
            Assert.Equal("Each part of the report must be 2000 characters or fewer.", IncidentRules.Check(tooLong));
        }
        Assert.Equal("Who was told is longer than 200 characters.",
            IncidentRules.Check(Fall with { WhoWasTold = new string('a', IncidentRules.MaxWhoWasToldLength + 1) }));
        Assert.Equal("The incident report has no id.", IncidentRules.Check(Fall with { Id = Guid.Empty }));
    }
}
