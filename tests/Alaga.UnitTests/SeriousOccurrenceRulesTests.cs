using Alaga.Data.Entities;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 3.5, task 1: a serious occurrence's checks, the 24 hours to report it to the ministry
/// (O. Reg. 137/15, s. 38(1)(b)) and its filing checklist.
/// </summary>
public class SeriousOccurrenceRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // Thursday, December 10, 2026, 2:30 PM in Toronto (EST, UTC-5).
    private static readonly DateOnly Day = new(2026, 12, 10);

    private static readonly DateTimeOffset Now = TimesheetRules.UtcOf(Day, new TimeOnly(14, 30), Toronto);

    private static StartOccurrenceInput Fire() => new(
        SeriousOccurrenceCategory.UnplannedDisruption, "Fire", Day, new TimeOnly(10, 15), Day, new TimeOnly(10, 20),
        "A fire in the kitchen; everyone left by the main door.", "Called 911; the children went to the church hall.");

    [Fact]
    public void AStart_NeedsTheKind_WhenItHappened_WhenYouBecameAware_AndWhatHappened()
    {
        Assert.Empty(SeriousOccurrenceRules.CheckStart(Fire(), Toronto, Now));
        Assert.Equal(
            [
                "Choose the kind of serious occurrence.",
                "Say when it happened: the day and the time.",
                "Say when you became aware of it: the day and the time.",
                "Say what happened.",
                "Say what was done straight away.",
            ],
            SeriousOccurrenceRules.CheckStart(new(null, null, null, null, null, null, " ", null), Toronto, Now));
        // Categories 3 and 5 always have a sub-category; 4's are for a missing child alone, and 2 has none.
        Assert.Equal(["Choose what kind of disruption it was."], SeriousOccurrenceRules.CheckStart(Fire() with { Subcategory = null }, Toronto, Now));
        Assert.Equal(["Choose what kind of injury or illness it was."],
            SeriousOccurrenceRules.CheckStart(Fire() with { Category = SeriousOccurrenceCategory.LifeThreateningInjuryOrIllness, Subcategory = "" }, Toronto, Now));
        Assert.Empty(SeriousOccurrenceRules.CheckStart(Fire() with { Category = SeriousOccurrenceCategory.MissingOrUnsupervised, Subcategory = null }, Toronto, Now));
        Assert.Equal(["Choose a sub-category from the list."],
            SeriousOccurrenceRules.CheckStart(Fire() with { Category = SeriousOccurrenceCategory.AbuseOrNeglect }, Toronto, Now));
        // Nothing in the future, and becoming aware comes after it happened.
        Assert.Equal(["When it happened can't be in the future.", "When you became aware can't be in the future."],
            SeriousOccurrenceRules.CheckStart(Fire() with { OccurredAt = new TimeOnly(15, 0), AwareAt = new TimeOnly(15, 0) }, Toronto, Now));
        Assert.Equal(["You can't have become aware of it before it happened."],
            SeriousOccurrenceRules.CheckStart(Fire() with { AwareAt = new TimeOnly(10, 0) }, Toronto, Now));
        Assert.Equal(["Keep what happened to 4,000 characters."],
            SeriousOccurrenceRules.CheckStart(Fire() with { WhatHappened = new string('x', 4001) }, Toronto, Now));
    }

    [Fact]
    public void TheCountdown_RunsFor24HoursFromBecomingAware_ThenSaysHowLate()
    {
        var aware = TimesheetRules.UtcOf(Day, new TimeOnly(10, 20), Toronto);
        Assert.Equal(aware.AddHours(24), SeriousOccurrenceRules.DueUtc(aware));

        var running = SeriousOccurrenceRules.Countdown(aware, null, Toronto, Now);
        Assert.Equal(CountdownState.Running, running.State);
        Assert.Equal("19 h 50 min left to report to the ministry: due by December 11, 2026 at 10:20 AM EST.", running.Text);

        // Seconds left round up to the minute, so it never says "0 min" while time remains.
        Assert.Equal("1 min left to report to the ministry: due by December 11, 2026 at 10:20 AM EST.",
            SeriousOccurrenceRules.Countdown(aware, null, Toronto, aware.AddHours(24).AddSeconds(-20)).Text);

        var overdue = SeriousOccurrenceRules.Countdown(aware, null, Toronto, aware.AddHours(26).AddMinutes(5));
        Assert.Equal(CountdownState.Overdue, overdue.State);
        Assert.Equal("Report to the ministry overdue by 2 h 5 min: it was due by December 11, 2026 at 10:20 AM EST.", overdue.Text);

        var onTime = SeriousOccurrenceRules.Countdown(aware, aware.AddHours(3), Toronto, aware.AddDays(5));
        Assert.Equal((CountdownState.ReportedOnTime, "Reported to the ministry December 10, 2026 at 1:20 PM EST, within the 24 hours."), (onTime.State, onTime.Text));
        var late = SeriousOccurrenceRules.Countdown(aware, aware.AddHours(25), Toronto, aware.AddDays(5));
        Assert.Equal((CountdownState.ReportedLate, "Reported to the ministry December 11, 2026 at 11:20 AM EST, 1 h after the 24 hours."), (late.State, late.Text));

        Assert.Equal(["45 min", "2 h", "47 h 59 min", "2 days", "3 days 4 h"],
            new[] { TimeSpan.FromMinutes(45), TimeSpan.FromHours(2), TimeSpan.FromMinutes(47 * 60 + 59), TimeSpan.FromHours(48), TimeSpan.FromHours(76) }
                .Select(SeriousOccurrenceRules.Span));
    }

    [Fact]
    public void TheChecklist_AsksForTheChildrensAidSociety_ForAbuseOrNeglectAlone()
    {
        var reported = new OccurrenceStepRow(Guid.NewGuid(), SeriousOccurrenceStepKind.MinistryReported, Now, "SO-1234", null, Now, "Dana Director");
        var update = new OccurrenceStepRow(Guid.NewGuid(), SeriousOccurrenceStepKind.Update, Now, null, "More", Now, "Dana Director");

        var fire = SeriousOccurrenceRules.Checklist(SeriousOccurrenceCategory.UnplannedDisruption, [reported, update]);
        Assert.Equal(
            [SeriousOccurrenceStepKind.MinistryReported, SeriousOccurrenceStepKind.FamiliesTold, SeriousOccurrenceStepKind.Posted],
            fire.Select(i => i.Kind));
        Assert.Same(reported, fire[0].Done);
        Assert.Equal("O. Reg. 137/15, s. 38(1)(b)", fire[0].Source);
        Assert.Equal("CCLS report number", fire[0].ReferenceLabel);
        Assert.Null(fire[1].Done);
        Assert.Contains("UNVERIFIED", fire[1].Source, StringComparison.Ordinal);
        Assert.Equal("O. Reg. 137/15, s. 38(1)(c)", fire[2].Source);
        Assert.Contains("10 business days", fire[2].Label, StringComparison.Ordinal);

        var abuse = SeriousOccurrenceRules.Checklist(SeriousOccurrenceCategory.AbuseOrNeglect, []);
        Assert.Equal(
            [SeriousOccurrenceStepKind.MinistryReported, SeriousOccurrenceStepKind.ChildrenAidReported, SeriousOccurrenceStepKind.FamiliesTold, SeriousOccurrenceStepKind.Posted],
            abuse.Select(i => i.Kind));
        Assert.StartsWith("Child, Youth and Family Services Act, 2017, s. 125", abuse[1].Source, StringComparison.Ordinal);
        Assert.All(abuse, i => Assert.Null(i.Done));
    }

    [Fact]
    public void AStep_NeedsWhenItWasDone_AfterTheOccurrence_AndAnUpdateSaysWhat()
    {
        var occurred = TimesheetRules.UtcOf(Day, new TimeOnly(10, 15), Toronto);
        OccurrenceStepInput Step(SeriousOccurrenceStepKind kind, int hour, string? note = null) => new(kind, Day, new TimeOnly(hour, 0), "SO-1", note);

        Assert.Empty(SeriousOccurrenceRules.CheckStep(Step(SeriousOccurrenceStepKind.MinistryReported, 12), occurred, Toronto, Now));
        Assert.Equal(["Say when it was done: the day and the time."],
            SeriousOccurrenceRules.CheckStep(new(SeriousOccurrenceStepKind.Posted, Day, null, null, null), occurred, Toronto, Now));
        Assert.Equal(["It can't have been done in the future."],
            SeriousOccurrenceRules.CheckStep(Step(SeriousOccurrenceStepKind.FamiliesTold, 16), occurred, Toronto, Now));
        Assert.Equal(["That's before the occurrence happened."],
            SeriousOccurrenceRules.CheckStep(Step(SeriousOccurrenceStepKind.FamiliesTold, 9), occurred, Toronto, Now));
        Assert.Equal(["Say what the update is."],
            SeriousOccurrenceRules.CheckStep(Step(SeriousOccurrenceStepKind.Update, 12, " "), occurred, Toronto, Now));
        Assert.Empty(SeriousOccurrenceRules.CheckStep(Step(SeriousOccurrenceStepKind.Update, 12, "The fire marshal visited."), occurred, Toronto, Now));
        Assert.Equal(["Keep the reference to 100 characters."],
            SeriousOccurrenceRules.CheckStep(Step(SeriousOccurrenceStepKind.MinistryReported, 12) with { Reference = new string('x', 101) }, occurred, Toronto, Now));
    }

    [Fact]
    public void TheNotice_NeedsASummaryAndTheAction_AndSaysHowLongItStaysUp()
    {
        Assert.Equal(["Write the summary of the report.", "Say what action was taken."], SeriousOccurrenceRules.CheckNotice(" ", null));
        Assert.Equal(["Keep the summary to 2,000 characters."], SeriousOccurrenceRules.CheckNotice(new string('x', 2001), "Done"));

        var before = SeriousOccurrenceRules.Posting(new DateOnly(2026, 12, 10), recorded: false);
        Assert.Equal(
            "If posted today, Thursday, December 10, 2026, keep it up until the end of Thursday, December 24, 2026: "
            + "10 business days after the day it goes up, not counting weekends, as O. Reg. 137/15, s. 38(1)(c) asks.",
            SeriousOccurrenceRules.PostingText(before));
        var posted = SeriousOccurrenceRules.Posting(new DateOnly(2026, 12, 18), recorded: true);
        Assert.Equal(
            "Posted Friday, December 18, 2026. Keep it up until the end of Tuesday, January 5, 2027: "
            + "10 business days after the day it goes up, not counting weekends, Christmas Day (December 25) or New Year's Day (January 1), as O. Reg. 137/15, s. 38(1)(c) asks.",
            SeriousOccurrenceRules.PostingText(posted));

        var notice = new NoticeRow(Guid.NewGuid(), "A child left the playground and was found within minutes.", "The gate now locks.", Now, "Dana Director");
        var parts = SeriousOccurrenceRules.NoticeParts("Sunrise Main Street", SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing, child found",
            Day, null, notice, before);
        Assert.Equal(
            [
                "Serious occurrence notification", "Sunrise Main Street",
                "Type of serious occurrence", "Category 4: Missing or temporarily unsupervised child (Missing, child found)",
                "Date of the occurrence", "Thursday, December 10, 2026",
                "Reported to the ministry", "Not yet",
                "Summary of the report", "A child left the playground and was found within minutes.",
                "Action taken", "The gate now locks.",
                "Posting period", SeriousOccurrenceRules.PostingText(before),
                "Posted under O. Reg. 137/15, s. 38(1)(c). Prepared by Dana Director with Alaga.",
            ],
            parts.Select(p => p.Text));
    }
}
