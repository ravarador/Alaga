using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Localization;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Kind = Alaga.Data.Entities.ReportableIncidentKind;
using Step = Alaga.Data.Entities.ReportableIncidentStepKind;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 9: an incident's checks, which are critical, where its two reports to the
/// province stand, and its checklist, before and after the Act's new rules start on March 1, 2027.
/// </summary>
public class ReportableIncidentRulesTests
{
    private const string Handbook = "Child care licensing handbook (September 2025), Part 3";

    private const string ReportingPage = "alberta.ca, Childcare – Report an incident, concern or complaint";

    private static readonly TimeZoneInfo Calgary = TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton");

    // Wednesday, December 9, 2026, 2:30 PM in Calgary; and a Tuesday after the new rules start.
    private static readonly DateOnly Day = new(2026, 12, 9);

    private static readonly DateOnly NewDay = new(2027, 3, 2);

    private static readonly DateTimeOffset Now = At(Day, 14, 30);

    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Calgary);

    /// <summary>It happened at 10:15 AM, and the licence holder knew at 10:20 AM.</summary>
    private static IncidentFacts Facts(Kind kind, DateOnly? day = null, bool police = false, bool disrupted = false) =>
        new(kind, police, disrupted, At(day ?? Day, 10, 15), At(day ?? Day, 10, 20));

    private static IncidentStepRow Done(Step kind, DateTimeOffset? at = null, string? reference = null) =>
        new(Guid.NewGuid(), kind, false, at ?? Now, reference, null, at ?? Now, "Dana Director");

    private static IncidentStepRow NotNeeded(Step kind) => new(Guid.NewGuid(), kind, true, Now, null, null, Now, "Dana Director");

    private static IReadOnlyList<IncidentChecklistItem> Checklist(IncidentFacts facts, params IncidentStepRow[] steps) =>
        ReportableIncidentRules.Checklist(facts, steps, Calgary, facts.AwareAtUtc.AddHours(1));

    private static StartIncidentInput Missing() => new(
        Kind.MissingChild, false, false, Day, new TimeOnly(10, 15), Day, new TimeOnly(10, 20),
        "Leo wasn't in the yard when we counted.", "Two of us searched; he was behind the shed.");

    [Fact]
    public void TheseIncidents_AreAlbertas()
    {
        Assert.Equal([Provinces.Alberta], Provinces.All.Where(ReportableIncidentRules.AppliesIn));
    }

    [Fact]
    public void EveryKindAndStep_HasItsOwnWords_InEnglishAndFrench()
    {
        foreach (var language in new[] { Languages.English, Languages.French })
        {
            var kinds = Languages.In(language, () => ReportableIncidentRules.Kinds.Select(ReportableIncidentRules.Describe).ToList());
            Assert.Equal(Enum.GetValues<Kind>().Length, kinds.Distinct().Count());
            Assert.All(kinds, words => Assert.Contains(' ', words));
            var steps = Languages.In(language, () => Enum.GetValues<Step>().Select(step => ReportableIncidentRules.StepText(step)).ToList());
            Assert.Equal(Enum.GetValues<Step>().Length, steps.Distinct().Count());
        }
        Assert.Equal("Enfant manquant", Languages.In("fr", () => ReportableIncidentRules.Describe(Kind.MissingChild)));
    }

    /// <summary>The kinds the province's page and the Act, s. 1(1.1), make critical by themselves.</summary>
    [Fact]
    public void ADeathAMissingChildAbuseAnInjuryOrThePolice_IsCritical_AndTheRestWhenItDisruptsCare()
    {
        Assert.Equal(
            [Kind.Illness, Kind.Closure, Kind.OffenceByChild, Kind.LeftAfterHours, Kind.Other],
            ReportableIncidentRules.Kinds.Where(kind => !ReportableIncidentRules.IsCritical(Facts(kind), [])));
        Assert.True(ReportableIncidentRules.IsCritical(Facts(Kind.Closure, disrupted: true), []));
        Assert.True(ReportableIncidentRules.IsCritical(Facts(Kind.Closure, police: true), []));
        // The police can come into it later.
        Assert.True(ReportableIncidentRules.IsCritical(Facts(Kind.Closure), [Done(Step.PoliceInvolved)]));

        Assert.Equal(
            "The province treats this as a critical incident. Start a safety plan right away. A licensing officer visits within one business day where possible, and approves the plan.",
            ReportableIncidentRules.CriticalText(hasNewRules: false));
        Assert.StartsWith("This is a critical incident (Early Learning and Child Care Act, s. 1(1.1)). ", ReportableIncidentRules.CriticalText(hasNewRules: true), StringComparison.Ordinal);
    }

    [Fact]
    public void AStart_NeedsTheKind_WhenItHappened_WhenYouBecameAware_AndWhatHappened()
    {
        Assert.Empty(ReportableIncidentRules.CheckStart(Missing(), Calgary, Now));
        Assert.Equal(
            [
                "Choose what kind of incident it is.",
                "Say when it happened: the day and the time.",
                "Say when you became aware of it: the day and the time.",
                "Say what happened.",
                "Say what was done straight away.",
            ],
            ReportableIncidentRules.CheckStart(new(null, false, false, null, null, Day, null, " ", null), Calgary, Now));
        Assert.Equal(["When it happened can't be in the future.", "When you became aware can't be in the future."],
            ReportableIncidentRules.CheckStart(Missing() with { OccurredAt = new TimeOnly(15, 0), AwareAt = new TimeOnly(15, 0) }, Calgary, Now));
        Assert.Equal(["You can't have become aware of it before it happened."],
            ReportableIncidentRules.CheckStart(Missing() with { AwareAt = new TimeOnly(10, 0) }, Calgary, Now));
        Assert.Equal(["What happened can be at most 4,000 characters.", "What was done straight away can be at most 2,000 characters."],
            ReportableIncidentRules.CheckStart(Missing() with { WhatHappened = new string('x', 4001), ActionTaken = new string('x', 2001) }, Calgary, Now));
        Assert.Empty(ReportableIncidentRules.CheckStart(Missing() with { WhatHappened = new string('x', 4000), ActionTaken = new string('x', 2000) }, Calgary, Now));
    }

    [Fact]
    public void AStep_NeedsWhenItWasDone_AfterTheIncident_AndAnUpdateSaysWhat()
    {
        var occurred = At(Day, 10, 15);
        IReadOnlyList<string> Check(Step kind, TimeOnly? at, string? reference = null, string? note = null) =>
            ReportableIncidentRules.CheckStep(new(kind, Day, at, reference, note), occurred, Calgary, Now);

        Assert.Empty(Check(Step.Reported, new(12, 0), "INC-1"));
        Assert.Equal(["Say when it was done: the day and the time."], Check(Step.Reported, null));
        Assert.Equal(["It can't have been done in the future."], Check(Step.ParentsTold, new(16, 0)));
        Assert.Equal(["That's before the incident happened."], Check(Step.ParentsTold, new(9, 0)));
        Assert.Equal(["Keep the reference to 100 characters.", "Keep the note to 2000 characters."],
            Check(Step.Reported, new(12, 0), new string('x', 101), new string('x', 2001)));
        Assert.Equal(["Say what the update is."], Check(Step.Update, new(12, 0), note: " "));
    }

    /// <summary>Handbook, Part 3: "Within two working days of the incident's occurrence".</summary>
    [Fact]
    public void TheWrittenReport_IsDueTwoWorkingDaysAfterItHappened_OrTheDayYouHeardOfIt()
    {
        Assert.Equal(new(2026, 12, 11), ReportableIncidentRules.WrittenReportDue(Day, Day));
        Assert.Equal(new(2026, 12, 29), ReportableIncidentRules.WrittenReportDue(new(2026, 12, 24), new(2026, 12, 24)));
        // Heard of the next day: still two days after it happened. A week later: that day.
        Assert.Equal(new(2026, 12, 11), ReportableIncidentRules.WrittenReportDue(Day, Day.AddDays(1)));
        Assert.Equal(new(2026, 12, 16), ReportableIncidentRules.WrittenReportDue(Day, Day.AddDays(7)));
    }

    [Fact]
    public void TheStanding_SaysHowLongTheReportHasWaited_ThenWhenTheWrittenOneIsDue()
    {
        var facts = Facts(Kind.MissingChild);
        IncidentStanding Standing(DateTimeOffset now, params IncidentStepRow[] steps) => ReportableIncidentRules.Standing(facts, steps, Calgary, now);

        Assert.Equal(
            new(IncidentUrgency.ReportNow, "Not reported yet. Report it now: the province asks for the report right away. You became aware of it December 9, 2026 at 10:20 AM ABT."),
            Standing(Now));
        Assert.Equal(IncidentUrgency.ReportNow, Standing(facts.AwareAtUtc.AddHours(24)).Urgency);
        Assert.Equal(
            new(IncidentUrgency.ReportLate, "Not reported yet, 2 days 3 h after you became aware of it. Report it now. The handbook allows up to 24 hours only when something outside your control stops you."),
            Standing(facts.AwareAtUtc.AddHours(51)));

        var reported = Done(Step.Reported, At(Day, 10, 45));
        Assert.Equal(
            new(IncidentUrgency.WrittenReportDue, "Reported December 9, 2026 at 10:45 AM ABT, 25 min after you became aware of it. The written report is due by the end of Friday, December 11, 2026."),
            Standing(At(Day.AddDays(2), 23, 59), reported));
        Assert.Equal(
            new(IncidentUrgency.WrittenReportLate, "Reported December 9, 2026 at 10:45 AM ABT, 25 min after you became aware of it. The written report was due by the end of Friday, December 11, 2026."),
            Standing(At(Day.AddDays(3), 0, 1), reported));
        // A report made as soon as it was known, or before the time put down for it.
        foreach (var at in new[] { facts.AwareAtUtc, facts.AwareAtUtc.AddMinutes(-3) })
        {
            Assert.StartsWith("Reported December 9, 2026 at 10:", Standing(Now, Done(Step.Reported, at)).Text, StringComparison.Ordinal);
            Assert.Contains(", as soon as you became aware of it. ", Standing(Now, Done(Step.Reported, at)).Text, StringComparison.Ordinal);
        }
        Assert.Equal(
            new(IncidentUrgency.Reported, "Reported December 9, 2026 at 10:45 AM ABT, 25 min after you became aware of it. The written report was sent December 10, 2026 at 9:00 AM ABT."),
            Standing(At(Day.AddDays(9), 9), reported, Done(Step.WrittenReport, At(Day.AddDays(1), 9))));

        Assert.Equal(
            "Pas encore signalé, 2 jours 3 h après que vous en avez pris connaissance. Signalez-le maintenant. Le guide n'accorde jusqu'à 24 heures que si une situation indépendante de votre volonté vous en empêche.",
            Languages.In("fr", () => Standing(facts.AwareAtUtc.AddHours(51)).Text));
    }

    [Fact]
    public void Today_TheChecklist_IsTheRegulationsAndTheHandbooks()
    {
        // Not critical: the parents, the report and the written report.
        var closure = Checklist(Facts(Kind.Closure));
        Assert.Equal([Step.ParentsTold, Step.Reported, Step.WrittenReport], closure.Select(i => i.Kind));
        Assert.Equal([Handbook, "Alta. Reg. 143/2008, Schedule 1, s. 7(2)", Handbook], closure.Select(i => i.Source));
        Assert.Equal(["No child was involved", null, null], closure.Select(i => i.NotNeededLabel));
        Assert.Equal("Tell the parents of each child involved, right away", closure[0].Label);
        Assert.Contains("1-844-644-5165", closure[1].Label, StringComparison.Ordinal);
        Assert.Equal(("The written report is due by the end of Friday, December 11, 2026.", false), (closure[2].Due, closure[2].IsLate));
        Assert.All(closure, i => Assert.Null(i.Recorded));

        // An injury is critical, and its parents' duty is in the regulation itself.
        var injury = Checklist(Facts(Kind.Injury));
        Assert.Equal([Step.ParentsTold, Step.Reported, Step.WrittenReport, Step.SafetyPlanAskedFor], injury.Select(i => i.Kind));
        Assert.Equal("Alta. Reg. 143/2008, Schedule 1, s. 6(a)", injury[0].Source);
        Assert.Null(injury[0].NotNeededLabel);
        Assert.Equal((ReportingPage, "They asked for one", "They don't need it"), (injury[3].Source, injury[3].DoneLabel, injury[3].NotNeededLabel));
        Assert.EndsWith("whether your licensing officer asks for it", injury[3].Label, StringComparison.Ordinal);

        // Abuse adds the hotline. A plan that was asked for is then approved; nothing is posted yet under today's rules.
        var abuse = Checklist(Facts(Kind.AbuseOrNeglect), Done(Step.SafetyPlanAskedFor));
        Assert.Equal([Step.ParentsTold, Step.Reported, Step.WrittenReport, Step.ChildInterventionTold, Step.SafetyPlanAskedFor, Step.SafetyPlanApproved], abuse.Select(i => i.Kind));
        Assert.Contains("1-800-387-5437", abuse[3].Label, StringComparison.Ordinal);
        Assert.Equal(("Child, Youth and Family Enhancement Act", "No child is believed to be at risk"), (abuse[3].Source, abuse[3].NotNeededLabel));
        // One that wasn't needs nothing more.
        Assert.DoesNotContain(Checklist(Facts(Kind.AbuseOrNeglect), NotNeeded(Step.SafetyPlanAskedFor)), i => i.Kind == Step.SafetyPlanApproved);
    }

    [Fact]
    public void FromMarch2027_TheChecklist_IsTheActs()
    {
        const string Act = "Early Learning and Child Care Act, s. ";

        // An allegation of abuse, after which licensing asked for "a safety plan or other measure": everything there is.
        var abuse = Checklist(Facts(Kind.AbuseOrNeglect, NewDay), Done(Step.SafetyPlanAskedFor));
        Assert.Equal(
            [
                (Step.ParentsTold, Act + "9.1(2)"),
                (Step.Reported, Act + "9.1(1)(b)"),
                (Step.WrittenReport, Handbook),
                (Step.ChildInterventionTold, "Child, Youth and Family Enhancement Act"),
                (Step.PoliceTold, Act + "9.1(4) and (5)"),
                (Step.SafetyPlanAskedFor, Act + "8.1(1)"),
                (Step.EveryParentTold, Act + "9.1(3)"),
                (Step.SafetyPlanApproved, Act + "8.1(2) and (3)"),
                (Step.SafetyPlanPosted, Act + "8.1(4) and 9(1)(c)"),
                (Step.EveryParentToldOfPosting, Act + "9(2)"),
            ],
            abuse.Select(i => (i.Kind, i.Source)));
        Assert.Equal("Tell the parents of each child directly affected, as soon as you can", abuse[0].Label);
        Assert.Equal("No grounds to believe that", abuse[4].NotNeededLabel);
        Assert.EndsWith("whether your licensing officer asks for it or for another measure", abuse[5].Label, StringComparison.Ordinal);
        Assert.Equal("They asked for neither", abuse[5].NotNeededLabel);
        Assert.All(abuse.Skip(7), i => Assert.Contains("the plan or measure", i.Label.Replace("approved ", "", StringComparison.Ordinal), StringComparison.Ordinal));

        // Every family is told what happened after a death, abuse or police involvement alone (s. 9.1(3)).
        bool EveryParent(IncidentFacts facts, params IncidentStepRow[] steps) =>
            Checklist(facts, [Done(Step.SafetyPlanAskedFor), .. steps]).Any(i => i.Kind == Step.EveryParentTold);
        Assert.True(EveryParent(Facts(Kind.Death, NewDay)));
        Assert.True(EveryParent(Facts(Kind.PoliceInvolvement, NewDay)));
        Assert.False(EveryParent(Facts(Kind.Injury, NewDay)));
        Assert.True(EveryParent(Facts(Kind.Injury, NewDay, police: true)));
        Assert.True(EveryParent(Facts(Kind.Injury, NewDay), Done(Step.PoliceInvolved)));
        Assert.DoesNotContain(Checklist(Facts(Kind.Death, NewDay)), i => i.Kind == Step.EveryParentTold);

        // One that isn't critical is reported under s. 9.1(1)(a), with no police or safety plan step.
        var illness = Checklist(Facts(Kind.Illness, NewDay));
        Assert.Equal([Step.ParentsTold, Step.Reported, Step.WrittenReport], illness.Select(i => i.Kind));
        Assert.Equal(Act + "9.1(1)(a)", illness[1].Source);
    }

    [Fact]
    public void TheNewRules_FollowTheDayYouBecameAware_AtTheCentre()
    {
        Assert.False(ReportableIncidentRules.HasNewRules(new(2027, 2, 28)));
        Assert.True(ReportableIncidentRules.HasNewRules(new(2027, 3, 1)));
        // Late on February 28 in Calgary is already March 1 in UTC; and an incident of February heard of in March.
        string Source(DateTimeOffset occurred, DateTimeOffset aware) => Checklist(new(Kind.Injury, false, false, occurred, aware))[1].Source;
        var february = At(new(2027, 2, 28), 23, 59);
        Assert.Equal(3, february.UtcDateTime.Month);
        Assert.Equal("Alta. Reg. 143/2008, Schedule 1, s. 7(2)", Source(february, february));
        Assert.Equal("Early Learning and Child Care Act, s. 9.1(1)(b)", Source(february, At(new(2027, 3, 1), 0)));
    }

    [Fact]
    public void AStepRecordedAsNotNeeded_IsDoneOnceItIs()
    {
        var facts = Facts(Kind.Injury, NewDay);
        IncidentStepRow? Police(params IncidentStepRow[] steps) => Checklist(facts, steps).Single(i => i.Kind == Step.PoliceTold).Recorded;

        Assert.Null(Police());
        Assert.True(Police(NotNeeded(Step.PoliceTold))!.NotNeeded);
        Assert.False(Police(NotNeeded(Step.PoliceTold), Done(Step.PoliceTold))!.NotNeeded);
        Assert.Contains(Step.SafetyPlanApproved, Checklist(facts, NotNeeded(Step.SafetyPlanAskedFor), Done(Step.SafetyPlanAskedFor)).Select(i => i.Kind));
        // Once recorded, the written report has no day to show.
        Assert.Null(Checklist(facts, Done(Step.WrittenReport)).Single(i => i.Kind == Step.WrittenReport).Due);
    }

    [Fact]
    public void ThePoliceAndASafetyPlan_CanStillComeIntoIt()
    {
        Assert.Equal([Step.PoliceInvolved, Step.SafetyPlanAskedFor], ReportableIncidentRules.CanStillHappen(Facts(Kind.Closure), []));
        // A critical one has the safety plan on its checklist already.
        Assert.Equal([Step.PoliceInvolved], ReportableIncidentRules.CanStillHappen(Facts(Kind.Injury), []));
        Assert.Empty(ReportableIncidentRules.CanStillHappen(Facts(Kind.PoliceInvolvement), []));
        // The police make it critical; a plan asked for is on the checklist from then on.
        Assert.Empty(ReportableIncidentRules.CanStillHappen(Facts(Kind.Closure), [Done(Step.PoliceInvolved)]));
        Assert.Equal([Step.PoliceInvolved], ReportableIncidentRules.CanStillHappen(Facts(Kind.Closure), [Done(Step.SafetyPlanAskedFor)]));
        Assert.Contains(Step.SafetyPlanAskedFor, Checklist(Facts(Kind.Closure), Done(Step.SafetyPlanAskedFor)).Select(i => i.Kind));
    }

    [Fact]
    public void TheAuditLog_SaysWhatWasStartedAndRecorded()
    {
        var (started, details) = AuditWords.Describe("ReportableIncident", AuditAction.Added,
            """{"ActionTaken":{"new":"Two of us searched."},"Kind":{"new":"MissingChild"},"WhatHappened":{"new":"Leo wasn't in the yard."}}""", null);
        Assert.Equal("Incident to report started: Missing child", started);
        Assert.Equal(["What happened: Leo wasn't in the yard.", "Done straight away: Two of us searched."], details);

        var (reported, more) = AuditWords.Describe("ReportableIncidentStep", AuditAction.Added,
            """{"Kind":{"new":"Reported"},"NotNeeded":{"new":false},"Note":{"new":"By phone"},"Reference":{"new":"INC-7"}}""", null);
        Assert.Equal("Incident to report: Reported to Child Care Licensing", reported);
        Assert.Equal(["Reference: INC-7", "Note: By phone"], more);

        const string Skipped = """{"Kind":{"new":"PoliceTold"},"NotNeeded":{"new":true}}""";
        Assert.Equal("Incident to report: No grounds to believe a criminal offence is involved", AuditWords.Describe("ReportableIncidentStep", AuditAction.Added, Skipped, null).Summary);
        Assert.Equal("Incident à signaler : Aucun motif de croire qu'une infraction criminelle est en cause",
            Languages.In("fr", () => AuditWords.Describe("ReportableIncidentStep", AuditAction.Added, Skipped, null).Summary));
    }
}
