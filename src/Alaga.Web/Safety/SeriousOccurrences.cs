using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Safety;

/// <summary>What a director fills in to start a serious occurrence; days and times at the centre.</summary>
public sealed record StartOccurrenceInput(
    SeriousOccurrenceCategory? Category,
    string? Subcategory,
    DateOnly? OccurredDay,
    TimeOnly? OccurredAt,
    DateOnly? AwareDay,
    TimeOnly? AwareAt,
    string? WhatHappened,
    string? ActionTaken);

/// <summary>A step done about a serious occurrence: when (at the centre), any reference, a note.</summary>
public sealed record OccurrenceStepInput(
    SeriousOccurrenceStepKind Kind,
    DateOnly? DoneDay,
    TimeOnly? DoneAt,
    string? Reference,
    string? Note);

public sealed record SafetyCentre(Guid Id, string Name);

public sealed record OccurrenceStepRow(
    Guid Id, SeriousOccurrenceStepKind Kind, DateTimeOffset DoneAtUtc, string? Reference, string? Note,
    DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>Where the 24 hours to report to the ministry stand.</summary>
public enum CountdownState
{
    Running,
    Overdue,
    ReportedOnTime,
    ReportedLate,
}

public sealed record OccurrenceCountdown(CountdownState State, DateTimeOffset DueUtc, string Text);

/// <summary>One item of the filing checklist: what to do, where the duty comes from, and whether it is done.</summary>
public sealed record ChecklistItem(SeriousOccurrenceStepKind Kind, string Label, string Source, string? ReferenceLabel, OccurrenceStepRow? Done);

/// <summary>The posting notice as prepared (Milestone 3.5, task 2).</summary>
public sealed record NoticeRow(Guid Id, string Summary, string ActionTaken, DateTimeOffset PreparedAtUtc, string PreparedByName);

/// <summary>
/// When the summary goes up and the last day it must stay up (s. 38(1)(c)), with the holidays in
/// between. <paramref name="Recorded"/> is false while it isn't posted yet: the days are then as if
/// it went up today.
/// </summary>
public sealed record PostingPeriod(DateOnly PostedOn, DateOnly LastDay, IReadOnlyList<(DateOnly Day, string Name)> Holidays, bool Recorded);

public sealed record OccurrenceSummary(
    Guid Id, SeriousOccurrenceCategory Category, string? Subcategory, DateTimeOffset OccurredAtUtc,
    OccurrenceCountdown Countdown, int ItemsLeft);

/// <param name="Today">The centre's local day now, and <paramref name="Now"/> its local time to the minute: the forms' defaults.</param>
public sealed record CentreOccurrences(Guid CentreId, string CentreName, string TimeZoneId, IReadOnlyList<OccurrenceSummary> Occurrences, DateOnly Today, TimeOnly Now);

public sealed record OccurrenceDetail(
    Guid Id, Guid CentreId, string CentreName, string TimeZoneId,
    SeriousOccurrenceCategory Category, string? Subcategory,
    DateTimeOffset OccurredAtUtc, DateTimeOffset AwareAtUtc,
    string WhatHappened, string ActionTaken,
    DateTimeOffset StartedAtUtc, string StartedByName,
    OccurrenceCountdown Countdown,
    IReadOnlyList<ChecklistItem> Checklist,
    IReadOnlyList<OccurrenceStepRow> Updates,
    DateOnly Today,
    TimeOnly Now,
    NoticeRow? Notice = null,
    int EarlierNotices = 0,
    PostingPeriod? Posting = null);

/// <summary>
/// The rules of a serious occurrence (Milestone 3.5, task 1), from O. Reg. 137/15 (e-Laws, read
/// Dec 6, 2026): the five kinds in s. 1(1), "serious occurrence"; the report to an inspector or
/// program adviser within 24 hours of the licensee or supervisor becoming aware (s. 38(1)(b)); the
/// summary of the report and the action taken, posted for at least 10 business days
/// (s. 38(1)(c)). The categories' numbers and sub-categories are the Child Care Centre Licensing
/// Manual's appendix "Reportable serious occurrences" (ontario.ca, read Dec 6, 2026).
/// </summary>
public static class SeriousOccurrenceRules
{
    /// <summary>
    /// Serious occurrences, with their categories, the 24 hours and the posting, are Ontario's. A
    /// centre elsewhere doesn't keep them: another province has its own list of incidents to report.
    /// </summary>
    public static bool AppliesIn(string province) => province == Provinces.Ontario;

    /// <summary>s. 38(1)(b): within 24 hours of the licensee or supervisor becoming aware.</summary>
    public static readonly TimeSpan ReportWithin = TimeSpan.FromHours(24);

    public static IReadOnlyList<SeriousOccurrenceCategory> Categories { get; } = Enum.GetValues<SeriousOccurrenceCategory>();

    /// <summary>"Category 4: Missing or temporarily unsupervised child".</summary>
    /// <remarks>
    /// Milestone 4.4: in French too. The French names are Claude's translation, UNVERIFIED against
    /// the French licensing manual ("Guide sur la délivrance des permis des centres de garde
    /// d'enfants", annexe "Incidents graves"), which couldn't be read from here; listed for review
    /// in docs/STATUS.md.
    /// </remarks>
    public static string Describe(SeriousOccurrenceCategory category) => category switch
    {
        SeriousOccurrenceCategory.Death => Words.Of("Category 1: Death of a child"),
        SeriousOccurrenceCategory.AbuseOrNeglect => Words.Of("Category 2: Abuse or neglect, or an allegation of it"),
        SeriousOccurrenceCategory.LifeThreateningInjuryOrIllness => Words.Of("Category 3: Life-threatening injury or illness"),
        SeriousOccurrenceCategory.MissingOrUnsupervised => Words.Of("Category 4: Missing or temporarily unsupervised child"),
        SeriousOccurrenceCategory.UnplannedDisruption => Words.Of("Category 5: Unplanned disruption of service"),
        _ => category.ToString(),
    };

    /// <summary>"Category 5: Unplanned disruption of service (Fire)".</summary>
    public static string Describe(SeriousOccurrenceCategory category, string? subcategory) =>
        // The sub-category is kept in English (it is one of Subcategories); it is translated as shown.
        subcategory is null ? Describe(category) : Words.Of("{0} ({1})", Describe(category), Words.Of(subcategory));

    /// <summary>
    /// The licensing manual's sub-categories (appendix "Reportable serious occurrences"). Category 4's
    /// are for a missing child; a child temporarily unsupervised has none.
    /// </summary>
    public static IReadOnlyList<string> Subcategories(SeriousOccurrenceCategory category) => category switch
    {
        SeriousOccurrenceCategory.LifeThreateningInjuryOrIllness => ["Injury", "Illness"],
        SeriousOccurrenceCategory.MissingOrUnsupervised => ["Missing, child found", "Missing, child still missing"],
        SeriousOccurrenceCategory.UnplannedDisruption =>
        [
            "Fire", "Flood", "Gas leak", "Carbon monoxide detected", "Outbreak", "Lockdown",
            "Other emergency relocation or temporary closure", "Public Health ordered closure",
        ],
        _ => [],
    };

    /// <summary>Whether a sub-category must be chosen: categories 3 and 5, where every occurrence has one.</summary>
    public static bool NeedsSubcategory(SeriousOccurrenceCategory category) =>
        category is SeriousOccurrenceCategory.LifeThreateningInjuryOrIllness or SeriousOccurrenceCategory.UnplannedDisruption;

    /// <summary>What is wrong with a new serious occurrence; empty when it can be started.</summary>
    public static IReadOnlyList<string> CheckStart(StartOccurrenceInput input, TimeZoneInfo zone, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Category is not { } category)
        {
            problems.Add(Words.Of("Choose the kind of serious occurrence."));
        }
        else if (string.IsNullOrWhiteSpace(input.Subcategory))
        {
            if (NeedsSubcategory(category))
            {
                problems.Add(category == SeriousOccurrenceCategory.UnplannedDisruption
                    ? Words.Of("Choose what kind of disruption it was.")
                    : Words.Of("Choose what kind of injury or illness it was."));
            }
        }
        else if (!Subcategories(category).Contains(input.Subcategory.Trim()))
        {
            problems.Add(Words.Of("Choose a sub-category from the list."));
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
        problems.AddRange(Text(input.WhatHappened, Words.Of("Say what happened."), "what happened", SeriousOccurrence.MaxWhatHappenedLength));
        problems.AddRange(Text(input.ActionTaken, Words.Of("Say what was done straight away."), "what was done", SeriousOccurrence.MaxActionTakenLength));
        return problems;
    }

    /// <summary>What is wrong with a step; empty when it can be recorded.</summary>
    public static IReadOnlyList<string> CheckStep(OccurrenceStepInput input, DateTimeOffset occurredAtUtc, TimeZoneInfo zone, DateTimeOffset now)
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
                problems.Add(Words.Of("That's before the occurrence happened."));
            }
        }
        if (input.Reference?.Trim() is { Length: > SeriousOccurrenceStep.MaxReferenceLength })
        {
            problems.Add(Words.Of("Keep the reference to {0} characters.", SeriousOccurrenceStep.MaxReferenceLength));
        }
        if (input.Kind == SeriousOccurrenceStepKind.Update && string.IsNullOrWhiteSpace(input.Note))
        {
            problems.Add(Words.Of("Say what the update is."));
        }
        else if (input.Note?.Trim() is { Length: > SeriousOccurrenceStep.MaxNoteLength })
        {
            problems.Add(Words.Of("Keep the note to {0} characters.", SeriousOccurrenceStep.MaxNoteLength));
        }
        return problems;
    }

    private static IEnumerable<string> Text(string? value, string missing, string what, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            yield return missing;
        }
        else if (value.Trim().Length > max)
        {
            yield return Words.Of("Keep {0} to {1} characters.", what, max.ToString("N0", CultureInfo.InvariantCulture));
        }
    }

    /// <summary>When the report to the ministry is due: 24 hours from becoming aware (s. 38(1)(b)).</summary>
    public static DateTimeOffset DueUtc(DateTimeOffset awareAtUtc) => awareAtUtc + ReportWithin;

    /// <summary>
    /// Where the 24 hours stand: "5 h 12 min left to report to the ministry: due by …", "Report
    /// to the ministry overdue by 2 h 5 min: it was due by …", or, once reported, whether it was on
    /// time.
    /// </summary>
    public static OccurrenceCountdown Countdown(DateTimeOffset awareAtUtc, DateTimeOffset? reportedAtUtc, TimeZoneInfo zone, DateTimeOffset now)
    {
        var due = DueUtc(awareAtUtc);
        var dueText = Alaga.Shared.DisplayTime.Format(due, zone);
        if (reportedAtUtc is { } reported)
        {
            return reported <= due
                ? new(CountdownState.ReportedOnTime, due, Words.Of("Reported to the ministry {0}, within the 24 hours.", Alaga.Shared.DisplayTime.Format(reported, zone)))
                : new(CountdownState.ReportedLate, due, Words.Of("Reported to the ministry {0}, {1} after the 24 hours.", Alaga.Shared.DisplayTime.Format(reported, zone), Span(reported - due)));
        }
        return now < due
            ? new(CountdownState.Running, due, Words.Of("{0} left to report to the ministry: due by {1}.", Span(due - now), dueText))
            : new(CountdownState.Overdue, due, Words.Of("Report to the ministry overdue by {0}: it was due by {1}.", Span(now - due), dueText));
    }

    /// <summary>"23 h 59 min", "45 min", "2 days 3 h". Whole minutes, rounded up while time is left.</summary>
    public static string Span(TimeSpan span)
    {
        var minutes = (int)Math.Ceiling(Math.Max(0, span.TotalMinutes));
        if (minutes >= 48 * 60)
        {
            var days = minutes / (24 * 60);
            var hours = minutes % (24 * 60) / 60;
            return hours == 0 ? Words.Of("{0} days", days) : Words.Of("{0} days {1} h", days, hours);
        }
        if (minutes >= 60)
        {
            return minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
        }
        return $"{minutes} min";
    }

    /// <summary>
    /// The filing checklist, in order. The children's aid society is for abuse or neglect alone.
    /// </summary>
    public static IReadOnlyList<ChecklistItem> Checklist(SeriousOccurrenceCategory category, IReadOnlyCollection<OccurrenceStepRow> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        OccurrenceStepRow? Done(SeriousOccurrenceStepKind kind) => steps.FirstOrDefault(s => s.Kind == kind);
        var items = new List<ChecklistItem>
        {
            new(SeriousOccurrenceStepKind.MinistryReported,
                Words.Of("Report it to the ministry in the Child Care Licensing System (CCLS) within 24 hours"),
                "O. Reg. 137/15, s. 38(1)(b)", Words.Of("CCLS report number"), Done(SeriousOccurrenceStepKind.MinistryReported)),
        };
        if (category == SeriousOccurrenceCategory.AbuseOrNeglect)
        {
            items.Add(new(SeriousOccurrenceStepKind.ChildrenAidReported,
                Words.Of("Report it to the children's aid society. Each person who suspects abuse or neglect reports it themselves, and doesn't rely on anyone else to"),
                "Child, Youth and Family Services Act, 2017, s. 125; licensing manual, appendix \"Reportable serious occurrences\"",
                Words.Of("Children's aid worker or file number"), Done(SeriousOccurrenceStepKind.ChildrenAidReported)));
        }
        // UNVERIFIED: telling the families is the practice taught to Ontario early childhood
        // educators (eCampus Ontario, "6.10 Serious Occurrences": "Affected families will be
        // contacted as soon as possible"); it wasn't found as a duty in O. Reg. 137/15.
        items.Add(new(SeriousOccurrenceStepKind.FamiliesTold,
            Words.Of("Tell the families of the children involved, as soon as possible"),
            Words.Of("Licensing practice (not found in O. Reg. 137/15: UNVERIFIED as a duty)"), null, Done(SeriousOccurrenceStepKind.FamiliesTold)));
        items.Add(new(SeriousOccurrenceStepKind.Posted,
            Words.Of("Post a summary of the report and the action taken, where it can be seen, for at least 10 business days"),
            "O. Reg. 137/15, s. 38(1)(c)", null, Done(SeriousOccurrenceStepKind.Posted)));
        return items;
    }

    /// <summary>What is wrong with a posting notice; empty when it can be saved.</summary>
    public static IReadOnlyList<string> CheckNotice(string? summary, string? actionTaken)
    {
        var problems = new List<string>();
        problems.AddRange(Text(summary, Words.Of("Write the summary of the report."), Words.Of("the summary"), SeriousOccurrenceNotice.MaxSummaryLength));
        problems.AddRange(Text(actionTaken, Words.Of("Say what action was taken."), Words.Of("the action taken"), SeriousOccurrenceNotice.MaxActionTakenLength));
        return problems;
    }

    /// <summary>The posting period for a summary that went up, or would go up, on <paramref name="postedOn"/>.</summary>
    public static PostingPeriod Posting(DateOnly postedOn, bool recorded)
    {
        var last = OntarioBusinessDays.PostingLastDay(postedOn);
        return new PostingPeriod(postedOn, last, OntarioBusinessDays.HolidaysBetween(postedOn.AddDays(1), last), recorded);
    }

    /// <summary>"Thursday, December 10, 2026".</summary>
    public static string LongDay(DateOnly day) => Dates.Format(day, "dddd, MMMM d, yyyy");

    /// <summary>
    /// "Posted Thursday, December 10, 2026. Keep it up until the end of Thursday, December 24, 2026: …",
    /// or, before it is posted, "If posted today, …, keep it up until the end of …".
    /// </summary>
    public static string PostingText(PostingPeriod posting)
    {
        ArgumentNullException.ThrowIfNull(posting);
        var names = posting.Holidays.Select(h => Words.Of("{0} ({1})", Words.Of(h.Name), Dates.Format(h.Day, "MMMM d"))).ToList();
        var holidays = names.Count switch
        {
            0 => "",
            1 => Words.Of(" or {0}", names[0]),
            _ => Words.Of(", {0} or {1}", string.Join(", ", names.SkipLast(1)), names[^1]),
        };
        var rule = Words.Of("{0} business days after the day it goes up, not counting weekends{1}, as O. Reg. 137/15, s. 38(1)(c) asks.",
            OntarioBusinessDays.PostingBusinessDays, holidays);
        return posting.Recorded
            ? Words.Of("Posted {0}. Keep it up until the end of {1}: {2}", LongDay(posting.PostedOn), LongDay(posting.LastDay), rule)
            : Words.Of("If posted today, {0}, keep it up until the end of {1}: {2}", LongDay(posting.PostedOn), LongDay(posting.LastDay), rule);
    }

    /// <summary>The notice as a document: what the PDF says, in order.</summary>
    public static IReadOnlyList<(Alaga.Web.Incidents.IncidentPdfMaker.Style Style, string Text)> NoticeParts(
        string centreName, SeriousOccurrenceCategory category, string? subcategory, DateOnly occurredOn, DateOnly? reportedOn,
        NoticeRow notice, PostingPeriod posting)
    {
        ArgumentNullException.ThrowIfNull(notice);
        ArgumentNullException.ThrowIfNull(posting);
        return
        [
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Title, Words.Of("Serious occurrence notification")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Subtitle, centreName),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Label, Words.Of("Type of serious occurrence")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Text, Describe(category, subcategory)),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Label, Words.Of("Date of the occurrence")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Text, LongDay(occurredOn)),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Label, Words.Of("Reported to the ministry")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Text, reportedOn is { } reported ? LongDay(reported) : Words.Of("Not yet")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Label, Words.Of("Summary of the report")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Text, notice.Summary),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Label, Words.Of("Action taken")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Text, notice.ActionTaken),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Label, Words.Of("Posting period")),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Text, PostingText(posting)),
            (Alaga.Web.Incidents.IncidentPdfMaker.Style.Small, Words.Of("Posted under O. Reg. 137/15, s. 38(1)(c). Prepared by {0} with Alaga.", notice.PreparedByName)),
        ];
    }

    /// <summary>"Reported to the ministry", for the audit log and the page.</summary>
    public static string StepText(SeriousOccurrenceStepKind kind) => kind switch
    {
        SeriousOccurrenceStepKind.MinistryReported => Words.Of("Reported to the ministry"),
        SeriousOccurrenceStepKind.ChildrenAidReported => Words.Of("Reported to the children's aid society"),
        SeriousOccurrenceStepKind.FamiliesTold => Words.Of("Families told"),
        SeriousOccurrenceStepKind.Posted => Words.Of("Summary posted"),
        SeriousOccurrenceStepKind.Update => Words.Of("Update"),
        _ => kind.ToString(),
    };
}

/// <summary>
/// Serious occurrences (Milestone 3.5, task 1): a centre's managers (<see cref="StaffAccess"/>)
/// start one, see the 24 hours to report it count down, and record each step of the filing
/// checklist and any updates. Rows go through the tenant-scoped context, so they stay in the
/// organisation and land in the audit log.
/// </summary>
public sealed class SeriousOccurrenceService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string NotFound = "That serious occurrence wasn't found.";

    public const string CentreNotFound = "That centre wasn't found.";

    public const string AlreadyRecorded = "That's already recorded.";

    public const string NoticeFirst = "Prepare the posting notice first.";

    public async Task<IReadOnlyList<SafetyCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centres = await db.Centres.AsNoTracking().Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken);
        return centres.Where(c => StaffAccess.CanManage(currentUser.User, c.Id))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(c => new SafetyCentre(c.Id, c.Name))
            .ToList();
    }

    /// <summary>
    /// A centre's serious occurrences, newest first, or null when the centre isn't the person's to
    /// manage or its province has none (<see cref="SeriousOccurrenceRules.AppliesIn"/>).
    /// </summary>
    public async Task<CentreOccurrences?> ListAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var occurrences = await db.SeriousOccurrences.AsNoTracking()
            .Where(o => o.CentreId == centreId)
            .OrderByDescending(o => o.AwareAtUtc)
            .ToListAsync(cancellationToken);
        var ids = occurrences.Select(o => o.Id).ToList();
        var steps = (await StepsAsync(db, s => ids.Contains(s.SeriousOccurrenceId), cancellationToken)).ToLookup(s => s.OccurrenceId, s => s.Row);
        var rows = occurrences.Select(o =>
        {
            var mine = steps[o.Id].ToList();
            var checklist = SeriousOccurrenceRules.Checklist(o.Category, mine);
            var reported = mine.FirstOrDefault(s => s.Kind == SeriousOccurrenceStepKind.MinistryReported)?.DoneAtUtc;
            return new OccurrenceSummary(o.Id, o.Category, o.Subcategory, o.OccurredAtUtc,
                SeriousOccurrenceRules.Countdown(o.AwareAtUtc, reported, zone, now), checklist.Count(i => i.Done is null));
        }).ToList();
        var (today, at) = LocalNow(zone, now);
        return new CentreOccurrences(centre.Id, centre.Name, centre.TimeZoneId, rows, today, at);
    }

    /// <summary>One serious occurrence, or null when it isn't there or isn't the person's to see.</summary>
    public async Task<OccurrenceDetail?> DetailAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var occurrence = await db.SeriousOccurrences.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (occurrence is null)
        {
            return null;
        }
        var centre = await CentreAsync(db, occurrence.CentreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var steps = (await StepsAsync(db, s => s.SeriousOccurrenceId == id, cancellationToken)).Select(s => s.Row).ToList();
        var reported = steps.FirstOrDefault(s => s.Kind == SeriousOccurrenceStepKind.MinistryReported)?.DoneAtUtc;
        var now = time.GetUtcNow();
        var (today, at) = LocalNow(zone, now);
        var notices = await db.SeriousOccurrenceNotices.AsNoTracking()
            .Where(n => n.SeriousOccurrenceId == id)
            .OrderByDescending(n => n.PreparedAtUtc)
            .Select(n => new NoticeRow(n.Id, n.Summary, n.ActionTaken, n.PreparedAtUtc, n.PreparedByName))
            .ToListAsync(cancellationToken);
        var posted = steps.FirstOrDefault(s => s.Kind == SeriousOccurrenceStepKind.Posted);
        var posting = SeriousOccurrenceRules.Posting(posted is null ? today : TimesheetRules.LocalDay(posted.DoneAtUtc, zone), posted is not null);
        return new OccurrenceDetail(
            occurrence.Id, centre.Id, centre.Name, centre.TimeZoneId, occurrence.Category, occurrence.Subcategory,
            occurrence.OccurredAtUtc, occurrence.AwareAtUtc, occurrence.WhatHappened, occurrence.ActionTaken,
            occurrence.StartedAtUtc, occurrence.StartedByName,
            SeriousOccurrenceRules.Countdown(occurrence.AwareAtUtc, reported, zone, now),
            SeriousOccurrenceRules.Checklist(occurrence.Category, steps),
            steps.Where(s => s.Kind == SeriousOccurrenceStepKind.Update).OrderBy(s => s.DoneAtUtc).ThenBy(s => s.RecordedAtUtc).ToList(),
            today,
            at,
            notices.FirstOrDefault(),
            Math.Max(0, notices.Count - 1),
            posting);
    }

    /// <summary>Starts a serious occurrence at a centre: its id, or what is wrong.</summary>
    public async Task<(Guid? Id, IReadOnlyList<string> Problems)> StartAsync(Guid centreId, StartOccurrenceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return (null, [Words.Of(CentreNotFound)]);
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var problems = SeriousOccurrenceRules.CheckStart(input, zone, now);
        if (problems.Count > 0)
        {
            return (null, problems);
        }
        var occurrence = new SeriousOccurrence
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Category = input.Category!.Value,
            Subcategory = string.IsNullOrWhiteSpace(input.Subcategory) ? null : input.Subcategory.Trim(),
            OccurredAtUtc = TimesheetRules.UtcOf(input.OccurredDay!.Value, input.OccurredAt!.Value, zone),
            AwareAtUtc = TimesheetRules.UtcOf(input.AwareDay!.Value, input.AwareAt!.Value, zone),
            WhatHappened = input.WhatHappened!.Trim(),
            ActionTaken = input.ActionTaken!.Trim(),
            StartedAtUtc = now,
            StartedByName = NameOf(),
        };
        db.SeriousOccurrences.Add(occurrence);
        await db.SaveChangesAsync(cancellationToken);
        return (occurrence.Id, []);
    }

    /// <summary>Records a step of the checklist, or an update. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordStepAsync(Guid occurrenceId, OccurrenceStepInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var occurrence = await db.SeriousOccurrences.AsNoTracking().SingleOrDefaultAsync(o => o.Id == occurrenceId, cancellationToken);
        var centre = occurrence is null ? null : await CentreAsync(db, occurrence.CentreId, cancellationToken);
        if (occurrence is null || centre is null)
        {
            return [Words.Of(NotFound)];
        }
        if (input.Kind == SeriousOccurrenceStepKind.ChildrenAidReported && occurrence.Category != SeriousOccurrenceCategory.AbuseOrNeglect)
        {
            return [Words.Of("The children's aid society step is for abuse or neglect.")];
        }
        if (input.Kind != SeriousOccurrenceStepKind.Update
            && await db.SeriousOccurrenceSteps.AnyAsync(s => s.SeriousOccurrenceId == occurrenceId && s.Kind == input.Kind, cancellationToken))
        {
            return [Words.Of(AlreadyRecorded)];
        }
        if (input.Kind == SeriousOccurrenceStepKind.Posted
            && !await db.SeriousOccurrenceNotices.AnyAsync(n => n.SeriousOccurrenceId == occurrenceId, cancellationToken))
        {
            return [Words.Of(NoticeFirst)];
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var now = time.GetUtcNow();
        var problems = SeriousOccurrenceRules.CheckStep(input, occurrence.OccurredAtUtc, zone, now);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.SeriousOccurrenceSteps.Add(new SeriousOccurrenceStep
        {
            Id = Guid.NewGuid(),
            OrganisationId = occurrence.OrganisationId,
            CentreId = occurrence.CentreId,
            SeriousOccurrenceId = occurrenceId,
            Kind = input.Kind,
            DoneAtUtc = TimesheetRules.UtcOf(input.DoneDay!.Value, input.DoneAt!.Value, zone),
            Reference = string.IsNullOrWhiteSpace(input.Reference) ? null : input.Reference.Trim(),
            Note = string.IsNullOrWhiteSpace(input.Note) ? null : input.Note.Trim(),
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

    /// <summary>
    /// Prepares the posting notice (Milestone 3.5, task 2): the summary of the report and the
    /// action taken. A new one replaces the one before, which is kept. Nothing when saved;
    /// otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> PrepareNoticeAsync(Guid occurrenceId, string? summary, string? actionTaken, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var occurrence = await db.SeriousOccurrences.AsNoTracking().SingleOrDefaultAsync(o => o.Id == occurrenceId, cancellationToken);
        if (occurrence is null || await CentreAsync(db, occurrence.CentreId, cancellationToken) is null)
        {
            return [Words.Of(NotFound)];
        }
        var problems = SeriousOccurrenceRules.CheckNotice(summary, actionTaken);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.SeriousOccurrenceNotices.Add(new SeriousOccurrenceNotice
        {
            Id = Guid.NewGuid(),
            OrganisationId = occurrence.OrganisationId,
            CentreId = occurrence.CentreId,
            SeriousOccurrenceId = occurrenceId,
            Summary = summary!.Trim(),
            ActionTaken = actionTaken!.Trim(),
            PreparedAtUtc = time.GetUtcNow(),
            PreparedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>The posting notice as a PDF, or null when there is none or it isn't the person's to see.</summary>
    public async Task<Alaga.Web.Incidents.IncidentPdfFile?> NoticePdfAsync(Guid occurrenceId, CancellationToken cancellationToken = default)
    {
        var detail = await DetailAsync(occurrenceId, cancellationToken);
        if (detail?.Notice is not { } notice || detail.Posting is not { } posting)
        {
            return null;
        }
        var zone = CentreTime.Zone(detail.TimeZoneId);
        var reported = detail.Checklist.FirstOrDefault(i => i.Kind == SeriousOccurrenceStepKind.MinistryReported)?.Done;
        var parts = SeriousOccurrenceRules.NoticeParts(
            detail.CentreName, detail.Category, detail.Subcategory, TimesheetRules.LocalDay(detail.OccurredAtUtc, zone),
            reported is null ? null : TimesheetRules.LocalDay(reported.DoneAtUtc, zone), notice, posting);
        var content = Alaga.Web.Incidents.IncidentPdfMaker.Make(parts, Words.Of("Serious occurrence notification"), detail.CentreName, notice.PreparedAtUtc,
            Words.Of("{0}, serious occurrence notification", detail.CentreName));
        return new Alaga.Web.Incidents.IncidentPdfFile(content, $"serious-occurrence-notice-{posting.PostedOn:yyyy-MM-dd}.pdf");
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId, string Province);

    private static (DateOnly Today, TimeOnly Now) LocalNow(TimeZoneInfo zone, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        return (DateOnly.FromDateTime(local), new TimeOnly(local.Hour, local.Minute));
    }

    /// <summary>The centre, when it is the person's to manage and in a province with serious occurrences.</summary>
    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId, c.Province))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && SeriousOccurrenceRules.AppliesIn(centre.Province) && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private static async Task<IReadOnlyList<(Guid OccurrenceId, OccurrenceStepRow Row)>> StepsAsync(
        AlagaDbContext db, System.Linq.Expressions.Expression<Func<SeriousOccurrenceStep, bool>> which, CancellationToken cancellationToken)
    {
        var rows = await db.SeriousOccurrenceSteps.AsNoTracking().Where(which).ToListAsync(cancellationToken);
        return rows.Select(s => (s.SeriousOccurrenceId, new OccurrenceStepRow(s.Id, s.Kind, s.DoneAtUtc, s.Reference, s.Note, s.RecordedAtUtc, s.RecordedByName))).ToList();
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= SeriousOccurrence.MaxNameLength ? name : name[..SeriousOccurrence.MaxNameLength];
    }
}
