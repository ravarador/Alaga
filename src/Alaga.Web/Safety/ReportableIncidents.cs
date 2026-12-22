using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Safety;

/// <summary>What a director fills in to start a reportable incident; days and times at the centre.</summary>
public sealed record StartIncidentInput(
    ReportableIncidentKind? Kind,
    bool PoliceInvolved,
    bool DisruptedCare,
    DateOnly? OccurredDay,
    TimeOnly? OccurredAt,
    DateOnly? AwareDay,
    TimeOnly? AwareAt,
    string? WhatHappened,
    string? ActionTaken);

/// <summary>A step done about an incident: when (at the centre), any reference, a note.</summary>
public sealed record IncidentStepInput(
    ReportableIncidentStepKind Kind,
    DateOnly? DoneDay,
    TimeOnly? DoneAt,
    string? Reference = null,
    string? Note = null);

public sealed record IncidentStepRow(
    Guid Id, ReportableIncidentStepKind Kind, bool NotNeeded, DateTimeOffset DoneAtUtc, string? Reference, string? Note,
    DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>What was recorded when the incident was started: all its checklist needs to know.</summary>
public sealed record IncidentFacts(
    ReportableIncidentKind Kind, bool PoliceInvolved, bool DisruptedCare, DateTimeOffset OccurredAtUtc, DateTimeOffset AwareAtUtc);

/// <summary>Where the two reports to the province stand, the most pressing first.</summary>
public enum IncidentUrgency
{
    /// <summary>Not reported, more than 24 hours after the licence holder became aware.</summary>
    ReportLate,

    /// <summary>Not reported yet.</summary>
    ReportNow,

    /// <summary>Reported; the written report's last day has passed.</summary>
    WrittenReportLate,

    /// <summary>Reported; the written report is still to be sent.</summary>
    WrittenReportDue,

    /// <summary>Both reports are made.</summary>
    Reported,
}

public sealed record IncidentStanding(IncidentUrgency Urgency, string Text);

/// <summary>One item of an incident's checklist: what to do, where the duty comes from, and whether it is done.</summary>
/// <param name="DoneLabel">What the button that records it says.</param>
/// <param name="NotNeededLabel">For a step that doesn't always apply, what the button that says so reads; null for one that always does.</param>
/// <param name="Due">The day it is due, as a sentence, while it isn't done.</param>
public sealed record IncidentChecklistItem(
    ReportableIncidentStepKind Kind, string Label, string Source, string DoneLabel, string? ReferenceLabel = null, string? NotNeededLabel = null,
    string? Due = null, bool IsLate = false, IncidentStepRow? Recorded = null);

public sealed record IncidentSummary(
    Guid Id, ReportableIncidentKind Kind, DateTimeOffset OccurredAtUtc, IncidentStanding Standing, int ItemsLeft);

/// <param name="Today">The centre's local day now, and <paramref name="Now"/> its local time to the minute: the forms' defaults.</param>
public sealed record CentreIncidents(Guid CentreId, string CentreName, string TimeZoneId, IReadOnlyList<IncidentSummary> Incidents, DateOnly Today, TimeOnly Now);

/// <param name="IsCritical">Whether it is a critical incident as things stand.</param>
/// <param name="HasNewRules">Whether the rules in force from March 1, 2027 apply to it.</param>
/// <param name="CanStillHappen">Steps that aren't on the checklist but could come later: the police, a safety plan.</param>
public sealed record IncidentDetail(
    Guid Id, Guid CentreId, string CentreName, string TimeZoneId, IncidentFacts Facts, bool IsCritical, bool HasNewRules,
    string WhatHappened, string ActionTaken, DateTimeOffset StartedAtUtc, string StartedByName,
    IncidentStanding Standing, IReadOnlyList<IncidentChecklistItem> Checklist, IReadOnlyList<ReportableIncidentStepKind> CanStillHappen,
    IReadOnlyList<IncidentStepRow> Updates, DateOnly Today, TimeOnly Now);

/// <summary>
/// What Alberta asks for after an incident (Alberta plan, task 9), and what changes for incidents
/// the licence holder becomes aware of from March 1, 2027.
/// <list type="bullet">
/// <item>Today: report every incident to the statutory director "forthwith" (Alta. Reg. 143/2008,
/// Schedule 1, s. 7(2)); after an accident or serious illness, see that the parent is told "forthwith"
/// (s. 6(a)). The Child care licensing handbook (September 2025), Part 3, lists the incidents, says to
/// report after contacting parents and emergency services, allows "up to 24 hours" when circumstances
/// outside the licence holder's control prevent it, and asks for the Incident Report form "Within two
/// working days of the incident's occurrence". The province's page "Childcare – Report an incident,
/// concern or complaint" (alberta.ca, read Dec 22, 2026) says how: in the Child Care Licensing Portal,
/// under Notes &amp; Activities. It names the critical incidents, for which a licensing officer visits
/// "within one business day, where possible", the program "will immediately develop a safety plan" and
/// the officer approves it.</item>
/// <item>From March 1, 2027: the Early Learning and Child Care Act as changed by Bill 35, the Education
/// and Childcare (Securing Parental Involvement) Statutes Amendment Act, 2026 (Royal Assent Dec 3,
/// 2026, SA 2026, c. 17), with its amendment A3. Critical incidents are defined (s. 1(1.1)). An
/// incident is reported "as soon as reasonably possible" and a critical one "immediately" (s. 9.1(1));
/// the parents of children directly affected are told as soon as reasonably possible (s. 9.1(2)); after
/// a death, abuse or police involvement for which the director requires "a safety plan or other
/// measure", so are the parents of all children (s. 9.1(3)); with reasonable grounds to believe a
/// criminal offence may be involved, a police officer is told immediately, in a corporation by the
/// individual it designates (s. 9.1(4) and (5)). The plan or other measure is submitted, approved and
/// carried out (s. 8.1(2) to (4)), posted "in a clearly visible and prominent place" (s. 9(1)(c)), and
/// the parents of all children are told of the posting (s. 9(2)).</item>
/// </list>
/// <para>
/// UNVERIFIED (docs/STATUS.md): the regulation was read in a daycare's copy current to September 30,
/// 2025, and the Act's changes in the bill and its amendment, not in the consolidated Act, because the
/// King's Printer's site was down on Dec 22, 2026. March 1, 2027 is the province's announced date; the
/// changes come into force on proclamation. The regulation, the handbook and its two working days may
/// be changed to match by then. Claude's readings, for an Alberta director to confirm: the new rules
/// follow the day the licence holder became aware; which kinds are plainly critical
/// (<see cref="IsPlainlyCritical"/>); and the two working days (<see cref="WrittenReportDue"/>).
/// </para>
/// </summary>
public static class ReportableIncidentRules
{
    /// <summary>The province's announced start of the Act's new rules.</summary>
    public static readonly DateOnly NewRulesFrom = new(2027, 3, 1);

    /// <summary>Handbook, Part 3: "up to 24 hours to make an initial report", only when it can't be made at once.</summary>
    public static readonly TimeSpan LongestDelay = TimeSpan.FromHours(24);

    /// <summary>Handbook, Part 3: "Within two working days".</summary>
    public const int WrittenReportWorkingDays = 2;

    /// <summary>The province's page on reporting: it links to the licensing portal and the safety plan form.</summary>
    public const string ProvincePage = "https://www.alberta.ca/childcare-report-an-incident-concern-or-complaint";

    private const string Regulation = "Alta. Reg. 143/2008, Schedule 1";

    private const string Act = "Early Learning and Child Care Act";

    private const string Handbook = "Child care licensing handbook (September 2025), Part 3";

    private const string ReportingPage = "alberta.ca, Childcare – Report an incident, concern or complaint";

    /// <summary>These incidents, with who is told and when, are Alberta's. Ontario has serious occurrences (<see cref="SeriousOccurrenceRules"/>).</summary>
    public static bool AppliesIn(string province) => province == Provinces.Alberta;

    /// <summary>Whether the new rules apply to an incident the licence holder became aware of on a day at the centre.</summary>
    public static bool HasNewRules(DateOnly awareOn) => awareOn >= NewRulesFrom;

    public static IReadOnlyList<ReportableIncidentKind> Kinds { get; } = Enum.GetValues<ReportableIncidentKind>();

    public static string Describe(ReportableIncidentKind kind) => kind switch
    {
        ReportableIncidentKind.Death => Words.Of("Death of a child"),
        ReportableIncidentKind.MissingChild => Words.Of("Missing child"),
        ReportableIncidentKind.AbuseOrNeglect => Words.Of("Abuse or neglect of a child, or an allegation of it"),
        ReportableIncidentKind.Injury => Words.Of("Accident or injury that needed emergency care or a night in hospital"),
        ReportableIncidentKind.Illness => Words.Of("Serious illness that needed emergency care or a night in hospital"),
        ReportableIncidentKind.MedicationError => Words.Of("Medication error that left a child seriously hurt or ill"),
        ReportableIncidentKind.Evacuation => Words.Of("Emergency evacuation, not a drill or a false alarm"),
        ReportableIncidentKind.Closure => Words.Of("Unexpected closure of the program"),
        ReportableIncidentKind.Intruder => Words.Of("Intruder at the centre"),
        ReportableIncidentKind.TakenWithoutCustody => Words.Of("Child taken by a parent or guardian without custody"),
        ReportableIncidentKind.OffenceByChild => Words.Of("Something a child did that would be a criminal offence"),
        ReportableIncidentKind.LeftAfterHours => Words.Of("Child left at the centre outside its hours"),
        ReportableIncidentKind.PoliceInvolvement => Words.Of("Police involvement with a child or the program"),
        ReportableIncidentKind.Other => Words.Of("Something else that may seriously affect a child's health or safety"),
        _ => kind.ToString(),
    };

    /// <summary>
    /// Whether a kind is a critical incident by itself. The province's page and the Act, s. 1(1.1), name
    /// a death (a), a missing child (b), abuse or neglect or an allegation of it (c), an injury with
    /// emergency medical attention or a hospital stay (d), police involvement (e), and an unplanned
    /// disruption that puts children at risk (f). Claude's reading where those words don't settle it: a
    /// child taken by someone without custody counts as missing, a serious medication error as an injury,
    /// and an evacuation or an intruder, which are reported only when children could be affected, as a
    /// disruption that puts them at risk.
    /// </summary>
    public static bool IsPlainlyCritical(ReportableIncidentKind kind) => kind is
        ReportableIncidentKind.Death or ReportableIncidentKind.MissingChild or ReportableIncidentKind.AbuseOrNeglect
        or ReportableIncidentKind.Injury or ReportableIncidentKind.MedicationError or ReportableIncidentKind.Evacuation
        or ReportableIncidentKind.Intruder or ReportableIncidentKind.TakenWithoutCustody or ReportableIncidentKind.PoliceInvolvement;

    /// <summary>Whether an incident is critical as things stand: by its kind, by police involvement, or by disrupting care.</summary>
    public static bool IsCritical(IncidentFacts facts, IReadOnlyCollection<IncidentStepRow> steps)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return IsPlainlyCritical(facts.Kind) || facts.DisruptedCare || PoliceAreInvolved(facts, steps);
    }

    /// <summary>What a critical incident means for the centre, for its page.</summary>
    public static string CriticalText(bool hasNewRules) => hasNewRules
        ? Words.Of("This is a critical incident ({0}). Start a safety plan right away. A licensing officer visits within one business day where possible, and approves the plan.", $"{Act}, s. 1(1.1)")
        : Words.Of("The province treats this as a critical incident. Start a safety plan right away. A licensing officer visits within one business day where possible, and approves the plan.");

    private static bool PoliceAreInvolved(IncidentFacts facts, IReadOnlyCollection<IncidentStepRow> steps) =>
        facts.PoliceInvolved || facts.Kind == ReportableIncidentKind.PoliceInvolvement || IsDone(steps, ReportableIncidentStepKind.PoliceInvolved);

    private static bool IsDone(IReadOnlyCollection<IncidentStepRow> steps, ReportableIncidentStepKind kind) => steps.Any(s => s.Kind == kind && !s.NotNeeded);

    /// <summary>What is wrong with a new incident; empty when it can be started.</summary>
    public static IReadOnlyList<string> CheckStart(StartIncidentInput input, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is null)
        {
            problems.Add(Words.Of("Choose what kind of incident it is."));
        }
        DateTimeOffset? occurred = null;
        if (input.OccurredDay is null || input.OccurredAt is null)
        {
            problems.Add(Words.Of("Say when it happened: the day and the time."));
        }
        else
        {
            occurred = TimesheetRules.UtcOf(input.OccurredDay.Value, input.OccurredAt.Value, zone);
            if (occurred > now)
            {
                problems.Add(Words.Of("When it happened can't be in the future."));
            }
        }
        if (input.AwareDay is null || input.AwareAt is null)
        {
            problems.Add(Words.Of("Say when you became aware of it: the day and the time."));
        }
        else
        {
            var aware = TimesheetRules.UtcOf(input.AwareDay.Value, input.AwareAt.Value, zone);
            if (aware > now)
            {
                problems.Add(Words.Of("When you became aware can't be in the future."));
            }
            else if (occurred is { } at && aware < at)
            {
                problems.Add(Words.Of("You can't have become aware of it before it happened."));
            }
        }
        if (string.IsNullOrWhiteSpace(input.WhatHappened))
        {
            problems.Add(Words.Of("Say what happened."));
        }
        else if (input.WhatHappened.Trim().Length > ReportableIncident.MaxWhatHappenedLength)
        {
            problems.Add(Words.Of("What happened can be at most {0:N0} characters.", ReportableIncident.MaxWhatHappenedLength));
        }
        if (string.IsNullOrWhiteSpace(input.ActionTaken))
        {
            problems.Add(Words.Of("Say what was done straight away."));
        }
        else if (input.ActionTaken.Trim().Length > ReportableIncident.MaxActionTakenLength)
        {
            problems.Add(Words.Of("What was done straight away can be at most {0:N0} characters.", ReportableIncident.MaxActionTakenLength));
        }
        return problems;
    }

    /// <summary>What is wrong with a step's time, reference and note; empty when it can be recorded.</summary>
    public static IReadOnlyList<string> CheckStep(IncidentStepInput input, DateTimeOffset occurredAtUtc, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.DoneDay is null || input.DoneAt is null)
        {
            problems.Add(Words.Of("Say when it was done: the day and the time."));
        }
        else
        {
            var done = TimesheetRules.UtcOf(input.DoneDay.Value, input.DoneAt.Value, zone);
            if (done > now)
            {
                problems.Add(Words.Of("It can't have been done in the future."));
            }
            else if (done < occurredAtUtc)
            {
                problems.Add(Words.Of("That's before the incident happened."));
            }
        }
        if (input.Reference?.Trim() is { Length: > ReportableIncidentStep.MaxReferenceLength })
        {
            problems.Add(Words.Of("Keep the reference to {0} characters.", ReportableIncidentStep.MaxReferenceLength));
        }
        if (input.Kind == ReportableIncidentStepKind.Update && string.IsNullOrWhiteSpace(input.Note))
        {
            problems.Add(Words.Of("Say what the update is."));
        }
        else if (input.Note?.Trim() is { Length: > ReportableIncidentStep.MaxNoteLength })
        {
            problems.Add(Words.Of("Keep the note to {0} characters.", ReportableIncidentStep.MaxNoteLength));
        }
        return problems;
    }

    /// <summary>
    /// The last day for the written report: the second working day after the day it happened, not
    /// counting that day. When the licence holder heard of it later than that, the day they did.
    /// </summary>
    public static DateOnly WrittenReportDue(DateOnly occurredOn, DateOnly awareOn)
    {
        var due = AlbertaWorkingDays.After(occurredOn, WrittenReportWorkingDays);
        return awareOn > due ? awareOn : due;
    }

    /// <summary>Where the two reports stand, with the times at the centre.</summary>
    public static IncidentStanding Standing(IncidentFacts facts, IReadOnlyCollection<IncidentStepRow> steps, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.FirstOrDefault(s => s.Kind == ReportableIncidentStepKind.Reported) is not { } reported)
        {
            var waited = now - facts.AwareAtUtc;
            return waited > LongestDelay
                ? new(IncidentUrgency.ReportLate, Words.Of("Not reported yet, {0} after you became aware of it. Report it now. The handbook allows up to 24 hours only when something outside your control stops you.", SeriousOccurrenceRules.Span(waited)))
                : new(IncidentUrgency.ReportNow, Words.Of("Not reported yet. Report it now: the province asks for the report right away. You became aware of it {0}.", DisplayTime.Format(facts.AwareAtUtc, zone)));
        }
        var first = reported.DoneAtUtc - facts.AwareAtUtc is var delay && delay < TimeSpan.FromMinutes(1)
            ? Words.Of("Reported {0}, as soon as you became aware of it.", DisplayTime.Format(reported.DoneAtUtc, zone))
            : Words.Of("Reported {0}, {1} after you became aware of it.", DisplayTime.Format(reported.DoneAtUtc, zone), SeriousOccurrenceRules.Span(delay));
        if (steps.FirstOrDefault(s => s.Kind == ReportableIncidentStepKind.WrittenReport) is { } written)
        {
            return new(IncidentUrgency.Reported, $"{first} {Words.Of("The written report was sent {0}.", DisplayTime.Format(written.DoneAtUtc, zone))}");
        }
        var (due, late) = WrittenReport(facts, zone, now);
        return new(late ? IncidentUrgency.WrittenReportLate : IncidentUrgency.WrittenReportDue, $"{first} {due}");
    }

    /// <summary>"The written report is due by the end of Tuesday, December 29, 2026.", and whether that day has passed.</summary>
    private static (string Text, bool IsLate) WrittenReport(IncidentFacts facts, TimeZoneInfo zone, DateTimeOffset now)
    {
        var due = WrittenReportDue(TimesheetRules.LocalDay(facts.OccurredAtUtc, zone), TimesheetRules.LocalDay(facts.AwareAtUtc, zone));
        var late = TimesheetRules.LocalDay(now, zone) > due;
        var day = SeriousOccurrenceRules.LongDay(due);
        return (late ? Words.Of("The written report was due by the end of {0}.", day) : Words.Of("The written report is due by the end of {0}.", day), late);
    }

    /// <summary>
    /// The checklist, in the order to do it. What the officer asked for, and what the police or the
    /// parents are told, follow from the steps recorded so far.
    /// </summary>
    public static IReadOnlyList<IncidentChecklistItem> Checklist(IncidentFacts facts, IReadOnlyCollection<IncidentStepRow> steps, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(steps);
        // A step first recorded as not needed and later as done is done.
        IncidentStepRow? Recorded(ReportableIncidentStepKind kind) => steps.Where(s => s.Kind == kind).OrderBy(s => s.NotNeeded).FirstOrDefault();
        var newRules = HasNewRules(TimesheetRules.LocalDay(facts.AwareAtUtc, zone));
        var critical = IsCritical(facts, steps);
        var markDone = Words.Of("Mark done");
        var items = new List<IncidentChecklistItem>
        {
            new(ReportableIncidentStepKind.ParentsTold,
                newRules
                    ? Words.Of("Tell the parents of each child directly affected, as soon as you can")
                    : Words.Of("Tell the parents of each child involved, right away"),
                newRules ? $"{Act}, s. 9.1(2)" : IsAccidentOrIllness(facts.Kind) ? $"{Regulation}, s. 6(a)" : Handbook,
                markDone,
                NotNeededLabel: CanHaveNoChild(facts.Kind) ? Words.Of("No child was involved") : null,
                Recorded: Recorded(ReportableIncidentStepKind.ParentsTold)),
            new(ReportableIncidentStepKind.Reported,
                Words.Of("Report it right away in the Child Care Licensing Portal, under Notes & Activities. If you can't, phone Childcare Connect at 1-844-644-5165"),
                newRules ? $"{Act}, s. 9.1(1)({(critical ? "b" : "a")})" : $"{Regulation}, s. 7(2)",
                markDone,
                ReferenceLabel: Words.Of("Report number, or who you spoke to"),
                Recorded: Recorded(ReportableIncidentStepKind.Reported)),
        };
        var written = Recorded(ReportableIncidentStepKind.WrittenReport);
        var (due, late) = WrittenReport(facts, zone, now);
        items.Add(new(ReportableIncidentStepKind.WrittenReport,
            Words.Of("Send the full written incident report within two working days. If the portal already has it, give that day and time"),
            Handbook, markDone, Due: written is null ? due : null, IsLate: written is null && late, Recorded: written));
        if (facts.Kind == ReportableIncidentKind.AbuseOrNeglect)
        {
            // The province's page: "If you believe a child is at risk"; its page on child abuse says the
            // Child, Youth and Family Enhancement Act "requires you to report a concern" (read Dec 22, 2026).
            items.Add(new(ReportableIncidentStepKind.ChildInterventionTold,
                Words.Of("If you believe a child is at risk, report it right away to the Child Abuse Hotline, 1-800-387-5437 (day or night), or to the police"),
                "Child, Youth and Family Enhancement Act", markDone,
                ReferenceLabel: Words.Of("Who you spoke to, or the file number"),
                NotNeededLabel: Words.Of("No child is believed to be at risk"),
                Recorded: Recorded(ReportableIncidentStepKind.ChildInterventionTold)));
        }
        if (newRules && critical)
        {
            items.Add(new(ReportableIncidentStepKind.PoliceTold,
                Words.Of("If there are reasonable grounds to believe a criminal offence may be involved, report it to a police officer right away. In a corporation, the person designated for this does it"),
                $"{Act}, s. 9.1(4) and (5)", markDone,
                ReferenceLabel: Words.Of("Officer's name or file number"),
                NotNeededLabel: Words.Of("No grounds to believe that"),
                Recorded: Recorded(ReportableIncidentStepKind.PoliceTold)));
        }
        if (critical || steps.Any(s => s.Kind == ReportableIncidentStepKind.SafetyPlanAskedFor))
        {
            items.Add(new(ReportableIncidentStepKind.SafetyPlanAskedFor,
                newRules
                    ? Words.Of("Start a safety plan right away, and record whether your licensing officer asks for it or for another measure")
                    : Words.Of("Start a safety plan right away, and record whether your licensing officer asks for it"),
                newRules ? $"{Act}, s. 8.1(1)" : ReportingPage,
                Words.Of("They asked for one"),
                NotNeededLabel: newRules ? Words.Of("They asked for neither") : Words.Of("They don't need it"),
                Recorded: Recorded(ReportableIncidentStepKind.SafetyPlanAskedFor)));
        }
        if (IsDone(steps, ReportableIncidentStepKind.SafetyPlanAskedFor))
        {
            if (newRules && (facts.Kind is ReportableIncidentKind.Death or ReportableIncidentKind.AbuseOrNeglect || PoliceAreInvolved(facts, steps)))
            {
                items.Add(new(ReportableIncidentStepKind.EveryParentTold,
                    Words.Of("Tell the parents of every child at the centre what type of critical incident happened, as soon as you can. Don't name anyone"),
                    $"{Act}, s. 9.1(3)", markDone, Recorded: Recorded(ReportableIncidentStepKind.EveryParentTold)));
            }
            items.Add(new(ReportableIncidentStepKind.SafetyPlanApproved,
                newRules
                    ? Words.Of("Send the plan or measure to your licensing officer by the day they gave you, and record when they approve it")
                    : Words.Of("Send the safety plan to your licensing officer by the day they gave you, and record when they approve it"),
                newRules ? $"{Act}, s. 8.1(2) and (3)" : ReportingPage, markDone, Recorded: Recorded(ReportableIncidentStepKind.SafetyPlanApproved)));
            if (newRules)
            {
                items.Add(new(ReportableIncidentStepKind.SafetyPlanPosted,
                    Words.Of("Put the approved plan or measure in place, and post it in a clearly visible and prominent place at the centre"),
                    $"{Act}, s. 8.1(4) and 9(1)(c)", markDone, Recorded: Recorded(ReportableIncidentStepKind.SafetyPlanPosted)));
                items.Add(new(ReportableIncidentStepKind.EveryParentToldOfPosting,
                    Words.Of("Tell the parents of every child that the plan or measure is posted"),
                    $"{Act}, s. 9(2)", markDone, Recorded: Recorded(ReportableIncidentStepKind.EveryParentToldOfPosting)));
            }
        }
        return items;
    }

    /// <summary>Schedule 1, s. 6 is about "an accident or serious illness involving a child".</summary>
    private static bool IsAccidentOrIllness(ReportableIncidentKind kind) =>
        kind is ReportableIncidentKind.Injury or ReportableIncidentKind.Illness or ReportableIncidentKind.MedicationError;

    /// <summary>The kinds that can happen with no child there.</summary>
    private static bool CanHaveNoChild(ReportableIncidentKind kind) =>
        kind is ReportableIncidentKind.Closure or ReportableIncidentKind.Evacuation or ReportableIncidentKind.Intruder
            or ReportableIncidentKind.PoliceInvolvement or ReportableIncidentKind.Other;

    /// <summary>What isn't on the checklist but can still happen, and would add to it.</summary>
    public static IReadOnlyList<ReportableIncidentStepKind> CanStillHappen(IncidentFacts facts, IReadOnlyCollection<IncidentStepRow> steps)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(steps);
        var kinds = new List<ReportableIncidentStepKind>();
        if (!PoliceAreInvolved(facts, steps))
        {
            kinds.Add(ReportableIncidentStepKind.PoliceInvolved);
        }
        if (!IsCritical(facts, steps) && steps.All(s => s.Kind != ReportableIncidentStepKind.SafetyPlanAskedFor))
        {
            kinds.Add(ReportableIncidentStepKind.SafetyPlanAskedFor);
        }
        return kinds;
    }

    /// <summary>"Reported to Child Care Licensing", for the page, the updates and the audit log.</summary>
    public static string StepText(ReportableIncidentStepKind kind, bool notNeeded = false) => (kind, notNeeded) switch
    {
        (ReportableIncidentStepKind.ParentsTold, false) => Words.Of("Parents told"),
        (ReportableIncidentStepKind.ParentsTold, true) => Words.Of("No child was involved"),
        (ReportableIncidentStepKind.Reported, _) => Words.Of("Reported to Child Care Licensing"),
        (ReportableIncidentStepKind.WrittenReport, _) => Words.Of("Written report sent"),
        (ReportableIncidentStepKind.ChildInterventionTold, false) => Words.Of("Reported to the Child Abuse Hotline or the police"),
        (ReportableIncidentStepKind.ChildInterventionTold, true) => Words.Of("No child is believed to be at risk"),
        (ReportableIncidentStepKind.PoliceTold, false) => Words.Of("Reported to the police"),
        (ReportableIncidentStepKind.PoliceTold, true) => Words.Of("No grounds to believe a criminal offence is involved"),
        (ReportableIncidentStepKind.PoliceInvolved, _) => Words.Of("The police became involved"),
        (ReportableIncidentStepKind.SafetyPlanAskedFor, false) => Words.Of("Licensing asked for a safety plan or another measure"),
        (ReportableIncidentStepKind.SafetyPlanAskedFor, true) => Words.Of("Licensing asked for no safety plan or other measure"),
        (ReportableIncidentStepKind.SafetyPlanApproved, _) => Words.Of("Safety plan or measure approved"),
        (ReportableIncidentStepKind.EveryParentTold, _) => Words.Of("Every child's parents told what type of incident it was"),
        (ReportableIncidentStepKind.SafetyPlanPosted, _) => Words.Of("Safety plan or measure posted"),
        (ReportableIncidentStepKind.EveryParentToldOfPosting, _) => Words.Of("Every child's parents told that the safety plan or measure is posted"),
        (ReportableIncidentStepKind.Update, _) => Words.Of("Update"),
        _ => kind.ToString(),
    };
}

/// <summary>
/// An Alberta centre's reportable incidents (Alberta plan, task 9): its managers
/// (<see cref="StaffAccess"/>) start one, see how long the report has waited, and record each step of
/// the checklist and any updates. Rows go through the tenant-scoped context, so they stay in the
/// organisation and land in the audit log.
/// </summary>
public sealed class ReportableIncidentService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string NotFound = "That incident wasn't found.";

    public const string CentreNotFound = "That centre wasn't found.";

    public const string AlreadyRecorded = "That's already recorded.";

    public const string NotOnTheChecklist = "That step isn't on this incident's checklist.";

    public const string ApprovalFirst = "Record the plan's approval first.";

    /// <summary>
    /// A centre's incidents, newest first, or null when the centre isn't the person's to manage or
    /// isn't in Alberta (<see cref="ReportableIncidentRules.AppliesIn"/>).
    /// </summary>
    public async Task<CentreIncidents?> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var incidents = await db.ReportableIncidents.AsNoTracking()
            .Where(i => i.CentreId == centreId)
            .OrderByDescending(i => i.AwareAtUtc)
            .ToListAsync(cancellationToken);
        var steps = (await db.ReportableIncidentSteps.AsNoTracking().Where(s => s.CentreId == centreId).ToListAsync(cancellationToken))
            .ToLookup(s => s.ReportableIncidentId, Row);
        var rows = incidents.Select(i =>
        {
            var (facts, mine) = (FactsOf(i), steps[i.Id].ToList());
            return new IncidentSummary(i.Id, i.Kind, i.OccurredAtUtc,
                ReportableIncidentRules.Standing(facts, mine, zone, now),
                ReportableIncidentRules.Checklist(facts, mine, zone, now).Count(item => item.Recorded is null));
        }).ToList();
        var (today, at) = LocalNow(zone, now);
        return new CentreIncidents(centre.Id, centre.Name, centre.TimeZoneId, rows, today, at);
    }

    /// <summary>One incident, or null when it isn't there or isn't the person's to see.</summary>
    public async Task<IncidentDetail?> DetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await FindAsync(db, id, cancellationToken) is not var (incident, centre, steps))
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var (today, at) = LocalNow(zone, now);
        var facts = FactsOf(incident);
        return new IncidentDetail(
            incident.Id, centre.Id, centre.Name, centre.TimeZoneId, facts,
            ReportableIncidentRules.IsCritical(facts, steps),
            ReportableIncidentRules.HasNewRules(TimesheetRules.LocalDay(incident.AwareAtUtc, zone)),
            incident.WhatHappened, incident.ActionTaken, incident.StartedAtUtc, incident.StartedByName,
            ReportableIncidentRules.Standing(facts, steps, zone, now),
            ReportableIncidentRules.Checklist(facts, steps, zone, now),
            ReportableIncidentRules.CanStillHappen(facts, steps),
            steps.Where(s => s.Kind is ReportableIncidentStepKind.Update or ReportableIncidentStepKind.PoliceInvolved)
                .OrderBy(s => s.DoneAtUtc).ThenBy(s => s.RecordedAtUtc).ToList(),
            today, at);
    }

    /// <summary>Starts an incident at a centre: its id, or what is wrong.</summary>
    public async Task<(Guid? Id, IReadOnlyList<string> Problems)> StartAsync(Guid centreId, StartIncidentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await CentreAsync(db, centreId, cancellationToken) is not { } centre)
        {
            return (null, [Words.Of(CentreNotFound)]);
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var problems = ReportableIncidentRules.CheckStart(input, zone, now);
        if (problems.Count > 0)
        {
            return (null, problems);
        }
        var kind = input.Kind!.Value;
        var incident = new ReportableIncident
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Kind = kind,
            PoliceInvolved = input.PoliceInvolved || kind == ReportableIncidentKind.PoliceInvolvement,
            // Asked only for the kinds that aren't critical by themselves.
            DisruptedCare = input.DisruptedCare && !ReportableIncidentRules.IsPlainlyCritical(kind),
            OccurredAtUtc = TimesheetRules.UtcOf(input.OccurredDay!.Value, input.OccurredAt!.Value, zone),
            AwareAtUtc = TimesheetRules.UtcOf(input.AwareDay!.Value, input.AwareAt!.Value, zone),
            WhatHappened = input.WhatHappened!.Trim(),
            ActionTaken = input.ActionTaken!.Trim(),
            StartedAtUtc = now,
            StartedByName = NameOf(),
        };
        db.ReportableIncidents.Add(incident);
        await db.SaveChangesAsync(cancellationToken);
        return (incident.Id, []);
    }

    /// <summary>Records a step as done, or an update. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordStepAsync(Guid incidentId, IncidentStepInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await FindAsync(db, incidentId, cancellationToken) is not var (incident, centre, steps))
        {
            return [Words.Of(NotFound)];
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var facts = FactsOf(incident);
        if (input.Kind != ReportableIncidentStepKind.Update)
        {
            if (steps.Any(s => s.Kind == input.Kind && !s.NotNeeded))
            {
                return [Words.Of(AlreadyRecorded)];
            }
            if (ReportableIncidentRules.Checklist(facts, steps, zone, now).All(i => i.Kind != input.Kind)
                && !ReportableIncidentRules.CanStillHappen(facts, steps).Contains(input.Kind))
            {
                return [Words.Of(NotOnTheChecklist)];
            }
            if (input.Kind is ReportableIncidentStepKind.SafetyPlanPosted or ReportableIncidentStepKind.EveryParentToldOfPosting
                && steps.All(s => s.Kind != ReportableIncidentStepKind.SafetyPlanApproved))
            {
                return [Words.Of(ApprovalFirst)];
            }
        }
        var problems = ReportableIncidentRules.CheckStep(input, incident.OccurredAtUtc, zone, now);
        if (problems.Count > 0)
        {
            return problems;
        }
        return await SaveAsync(db, incident, input.Kind, notNeeded: false,
            TimesheetRules.UtcOf(input.DoneDay!.Value, input.DoneAt!.Value, zone), input.Reference, input.Note, now, cancellationToken);
    }

    /// <summary>
    /// Records that a step doesn't apply, as of now. If it turns out to, it can still be recorded as
    /// done. Nothing when saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> RecordNotNeededAsync(Guid incidentId, ReportableIncidentStepKind kind, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await FindAsync(db, incidentId, cancellationToken) is not var (incident, centre, steps))
        {
            return [Words.Of(NotFound)];
        }
        if (steps.Any(s => s.Kind == kind))
        {
            return [Words.Of(AlreadyRecorded)];
        }
        var now = time.GetUtcNow();
        if (ReportableIncidentRules.Checklist(FactsOf(incident), steps, CentreTime.Zone(centre.TimeZoneId), now)
            .All(i => i.Kind != kind || i.NotNeededLabel is null))
        {
            return [Words.Of(NotOnTheChecklist)];
        }
        return await SaveAsync(db, incident, kind, notNeeded: true, now, null, null, now, cancellationToken);
    }

    private async Task<IReadOnlyList<string>> SaveAsync(
        AlagaDbContext db, ReportableIncident incident, ReportableIncidentStepKind kind, bool notNeeded, DateTimeOffset doneAtUtc,
        string? reference, string? note, DateTimeOffset now, CancellationToken cancellationToken)
    {
        db.ReportableIncidentSteps.Add(new ReportableIncidentStep
        {
            Id = Guid.NewGuid(),
            OrganisationId = incident.OrganisationId,
            CentreId = incident.CentreId,
            ReportableIncidentId = incident.Id,
            Kind = kind,
            NotNeeded = notNeeded,
            DoneAtUtc = doneAtUtc,
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            RecordedAtUtc = now,
            RecordedByName = NameOf(),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // 2601, 2627: SQL Server's duplicate-key errors. Someone recorded the same step at
            // the same moment, and theirs was stored first.
            return [Words.Of(AlreadyRecorded)];
        }
        return [];
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId, string Province);

    /// <summary>The incident with its centre and steps, when it is the person's to see.</summary>
    private async Task<(ReportableIncident Incident, CentreRow Centre, IReadOnlyList<IncidentStepRow> Steps)?> FindAsync(
        AlagaDbContext db, Guid id, CancellationToken cancellationToken)
    {
        var incident = await db.ReportableIncidents.AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, cancellationToken);
        if (incident is null || await CentreAsync(db, incident.CentreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var steps = await db.ReportableIncidentSteps.AsNoTracking().Where(s => s.ReportableIncidentId == id).ToListAsync(cancellationToken);
        return (incident, centre, steps.Select(Row).ToList());
    }

    /// <summary>The centre, when it is the person's to manage and in Alberta.</summary>
    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId, c.Province))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && ReportableIncidentRules.AppliesIn(centre.Province) && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private static IncidentFacts FactsOf(ReportableIncident incident) =>
        new(incident.Kind, incident.PoliceInvolved, incident.DisruptedCare, incident.OccurredAtUtc, incident.AwareAtUtc);

    private static IncidentStepRow Row(ReportableIncidentStep step) =>
        new(step.Id, step.Kind, step.NotNeeded, step.DoneAtUtc, step.Reference, step.Note, step.RecordedAtUtc, step.RecordedByName);

    private static (DateOnly Today, TimeOnly Now) LocalNow(TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        return (DateOnly.FromDateTime(local), new TimeOnly(local.Hour, local.Minute));
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= ReportableIncident.MaxNameLength ? name : name[..ReportableIncident.MaxNameLength];
    }
}
