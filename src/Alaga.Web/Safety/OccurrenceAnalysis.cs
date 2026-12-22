using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Ratios;
using Alaga.Web.Identity;
using Alaga.Web.Incidents;
using Alaga.Web.Schedule;
using Alaga.Web.Staff;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Safety;

/// <summary>A serious occurrence as the yearly analysis sees it; days and times at the centre.</summary>
public sealed record AnalysedOccurrence(
    Guid Id, SeriousOccurrenceCategory Category, string? Subcategory, DateOnly OccurredOn, TimeOnly OccurredAt,
    DateTimeOffset AwareAtUtc, DateTimeOffset? ReportedAtUtc, string WhatHappened, string ActionTaken, IReadOnlyList<string> Updates);

/// <summary>How many of a kind.</summary>
public sealed record AnalysisCount(string Label, int Count);

/// <summary>A year's serious occurrences, counted.</summary>
public sealed record YearSummary(
    int Total, IReadOnlyList<AnalysisCount> ByCategory, IReadOnlyList<AnalysisCount> BySubcategory, IReadOnlyList<AnalysisCount> ByMonth,
    IReadOnlyList<AnalysisCount> ByTimeOfDay, int ReportedInTime, int ReportedLate, int NotReported, IReadOnlyList<string> Patterns);

public sealed record AnalysisRow(Guid Id, string Patterns, string Actions, DateTimeOffset PreparedAtUtc, string PreparedByName);

public sealed record AnalysisInput(string? Patterns, string? Actions);

public sealed record YearAnalysis(
    Guid CentreId, string CentreName, string TimeZoneId, int Year, IReadOnlyList<AnalysedOccurrence> Occurrences, YearSummary Summary,
    AnalysisRow? Analysis, IReadOnlyList<AnalysisRow> EarlierAnalyses);

/// <summary>A year that can be analysed, with how many serious occurrences it had.</summary>
public sealed record AnalysisYear(int Year, int Count);

/// <summary>
/// The yearly serious occurrence analysis (Milestone 3.5, task 6). A licensee prepares a yearly
/// report of its serious occurrences to see patterns, and the program adviser reviews it at the
/// licensing visit: UNVERIFIED, from eCampus Ontario's "6.10 Serious Occurrences" (read Dec 6,
/// 2026), not found in O. Reg. 137/15. Alaga counts a calendar year's occurrences by category,
/// sub-category, month and time of day, and how each was reported against the 24 hours of
/// s. 38(1)(b), and names what repeats; the director writes the patterns and the actions.
/// </summary>
public static class OccurrenceAnalysisRules
{
    /// <summary>The counts and the patterns found in a year's occurrences.</summary>
    public static YearSummary Summarise(IReadOnlyList<AnalysedOccurrence> occurrences)
    {
        ArgumentNullException.ThrowIfNull(occurrences);
        var byCategory = SeriousOccurrenceRules.Categories
            .Select(c => new AnalysisCount(SeriousOccurrenceRules.Describe(c), occurrences.Count(o => o.Category == c)))
            .ToList();
        var bySubcategory = occurrences
            .Where(o => o.Subcategory is not null)
            .GroupBy(o => SeriousOccurrenceRules.Describe(o.Category, o.Subcategory))
            .Select(g => new AnalysisCount(g.Key, g.Count()))
            .OrderByDescending(c => c.Count).ThenBy(c => c.Label, StringComparer.Ordinal)
            .ToList();
        var byMonth = Enumerable.Range(1, 12)
            .Select(m => new AnalysisCount(Dates.Format(new DateOnly(2000, m, 1), "MMMM"), occurrences.Count(o => o.OccurredOn.Month == m)))
            .ToList();
        // The parts of the day, with how a sentence says each.
        (string Label, string Phrase, Func<int, bool> Holds)[] parts =
        [
            (Words.Of("Before 9 AM"), Words.Of("[time of day] before 9 AM"), h => h < 9),
            (Words.Of("9 AM to noon"), Words.Of("between 9 AM and noon"), h => h is >= 9 and < 12),
            (Words.Of("Noon to 3 PM"), Words.Of("between noon and 3 PM"), h => h is >= 12 and < 15),
            (Words.Of("3 PM and later"), Words.Of("at 3 PM or later"), h => h >= 15),
        ];
        var byTime = parts.Select(p => new AnalysisCount(p.Label, occurrences.Count(o => p.Holds(o.OccurredAt.Hour)))).ToList();
        var inTime = occurrences.Count(o => o.ReportedAtUtc is { } r && r <= SeriousOccurrenceRules.DueUtc(o.AwareAtUtc));
        var late = occurrences.Count(o => o.ReportedAtUtc is { } r && r > SeriousOccurrenceRules.DueUtc(o.AwareAtUtc));
        var notReported = occurrences.Count(o => o.ReportedAtUtc is null);

        var patterns = new List<string>();
        foreach (var kind in occurrences.GroupBy(o => SeriousOccurrenceRules.Describe(o.Category, o.Subcategory)).Where(g => g.Count() > 1)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
        {
            patterns.Add(Words.Of("{0} of the same kind: {1}.", kind.Count(), kind.Key));
        }
        foreach (var month in byMonth.Where(m => m.Count > 1))
        {
            patterns.Add(Words.Of("{0} in {1}.", month.Count, month.Label));
        }
        // More than half at one part of the day, when there are at least three.
        var busiest = Enumerable.Range(0, parts.Length).OrderByDescending(i => byTime[i].Count).First();
        if (occurrences.Count > 2 && byTime[busiest].Count * 2 > occurrences.Count)
        {
            patterns.Add(Words.Of("{0} of {1} happened {2}.", byTime[busiest].Count, occurrences.Count, parts[busiest].Phrase));
        }
        if (late > 0)
        {
            patterns.Add(late == 1 ? Words.Of("1 was reported to the ministry after the 24 hours.") : Words.Of("{0} were reported to the ministry after the 24 hours.", late));
        }
        if (notReported > 0)
        {
            patterns.Add(notReported == 1 ? Words.Of("1 has no ministry report recorded.") : Words.Of("{0} have no ministry report recorded.", notReported));
        }
        return new YearSummary(occurrences.Count, byCategory, bySubcategory, byMonth, byTime, inTime, late, notReported, patterns);
    }

    /// <summary>What is wrong with the director's analysis; empty when it can be saved.</summary>
    public static IReadOnlyList<string> Check(AnalysisInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(input.Patterns))
        {
            problems.Add(Words.Of("Write the patterns you see, or that there are none."));
        }
        else if (input.Patterns.Trim().Length > SeriousOccurrenceAnalysis.MaxTextLength)
        {
            problems.Add(Words.Of("Keep the patterns to {0:N0} characters.", SeriousOccurrenceAnalysis.MaxTextLength));
        }
        if (string.IsNullOrWhiteSpace(input.Actions))
        {
            problems.Add(Words.Of("Write what will be done, or that nothing more is needed."));
        }
        else if (input.Actions.Trim().Length > SeriousOccurrenceAnalysis.MaxTextLength)
        {
            problems.Add(Words.Of("Keep what will be done to {0:N0} characters.", SeriousOccurrenceAnalysis.MaxTextLength));
        }
        return problems;
    }

    /// <summary>"Reported within the 24 hours", "Reported after the 24 hours", "Not reported".</summary>
    public static string Reporting(AnalysedOccurrence occurrence)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        return occurrence.ReportedAtUtc is not { } reported ? Words.Of("No ministry report recorded")
            : reported <= SeriousOccurrenceRules.DueUtc(occurrence.AwareAtUtc) ? Words.Of("Reported within the 24 hours")
            : Words.Of("Reported after the 24 hours");
    }

    /// <summary>The analysis as a document for the program adviser: what the PDF says, in order.</summary>
    public static IReadOnlyList<(IncidentPdfMaker.Style Style, string Text)> Parts(YearAnalysis analysis)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        var summary = analysis.Summary;
        var parts = new List<(IncidentPdfMaker.Style, string)>
        {
            (IncidentPdfMaker.Style.Title, Words.Of("Serious occurrences in {0}: yearly analysis", analysis.Year)),
            (IncidentPdfMaker.Style.Subtitle, analysis.CentreName),
            (IncidentPdfMaker.Style.Heading, Words.Of("The year in numbers")),
            (IncidentPdfMaker.Style.Text, summary.Total == 1 ? Words.Of("1 serious occurrence.") : Words.Of("{0} serious occurrences.", summary.Total)),
            (IncidentPdfMaker.Style.Label, Words.Of("By category")),
            (IncidentPdfMaker.Style.Text, string.Join("\n", summary.ByCategory.Select(c => Words.Of("{0}: {1}", c.Label, c.Count)))),
        };
        if (summary.BySubcategory.Count > 0)
        {
            parts.Add((IncidentPdfMaker.Style.Label, Words.Of("By sub-category")));
            parts.Add((IncidentPdfMaker.Style.Text, string.Join("\n", summary.BySubcategory.Select(c => Words.Of("{0}: {1}", c.Label, c.Count)))));
        }
        parts.Add((IncidentPdfMaker.Style.Label, Words.Of("By month")));
        parts.Add((IncidentPdfMaker.Style.Text, string.Join("\n", summary.ByMonth.Where(m => m.Count > 0).Select(m => Words.Of("{0}: {1}", m.Label, m.Count))) is { Length: > 0 } months ? months : Words.Of("None.")));
        parts.Add((IncidentPdfMaker.Style.Label, Words.Of("By time of day")));
        parts.Add((IncidentPdfMaker.Style.Text, string.Join("\n", summary.ByTimeOfDay.Select(t => Words.Of("{0}: {1}", t.Label, t.Count)))));
        parts.Add((IncidentPdfMaker.Style.Label, Words.Of("Reported to the ministry (O. Reg. 137/15, s. 38(1)(b))")));
        parts.Add((IncidentPdfMaker.Style.Text, Words.Of("Within the 24 hours: {0}", summary.ReportedInTime) + "\n" + Words.Of("After the 24 hours: {0}", summary.ReportedLate)
            + "\n" + Words.Of("No report recorded: {0}", summary.NotReported)));
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("What repeats")));
        parts.Add((IncidentPdfMaker.Style.Text, summary.Patterns.Count > 0 ? string.Join("\n", summary.Patterns) : Words.Of("Nothing repeats.")));
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("Patterns seen")));
        parts.Add((IncidentPdfMaker.Style.Text, analysis.Analysis?.Patterns ?? Words.Of("Not written yet.")));
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("What will be done")));
        parts.Add((IncidentPdfMaker.Style.Text, analysis.Analysis?.Actions ?? Words.Of("Not written yet.")));
        parts.Add((IncidentPdfMaker.Style.Heading, Words.Of("Each serious occurrence")));
        foreach (var occurrence in analysis.Occurrences)
        {
            parts.Add((IncidentPdfMaker.Style.Label,
                Words.Of("{0}: {1}", SeriousOccurrenceRules.LongDay(occurrence.OccurredOn), SeriousOccurrenceRules.Describe(occurrence.Category, occurrence.Subcategory))));
            var text = Words.Of("What happened: {0}", occurrence.WhatHappened) + "\n" + Words.Of("What was done straight away: {0}", occurrence.ActionTaken)
                + $"\n{Reporting(occurrence)}.";
            if (occurrence.Updates.Count > 0)
            {
                text += "\n" + Words.Of("Updates: {0}", string.Join(" / ", occurrence.Updates));
            }
            parts.Add((IncidentPdfMaker.Style.Text, text));
        }
        if (analysis.Occurrences.Count == 0)
        {
            parts.Add((IncidentPdfMaker.Style.Text, Words.Of("None.")));
        }
        parts.Add((IncidentPdfMaker.Style.Small, analysis.Analysis is { } written
            ? Words.Of("Analysis by {0}, {1}. Prepared with Alaga.", written.PreparedByName, written.PreparedAtUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            : Words.Of("Prepared with Alaga.")));
        return parts;
    }
}

/// <summary>
/// The yearly analysis (Milestone 3.5, task 6), for a centre's managers (<see cref="StaffAccess"/>):
/// the year's occurrences counted, and the director's patterns and actions, kept in versions.
/// </summary>
public sealed class OccurrenceAnalysisService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string CentreNotFound = "That centre wasn't found.";

    /// <summary>
    /// The years to offer: this one, and each earlier one with a serious occurrence; null when the
    /// centre isn't the person's, or its province has no serious occurrences.
    /// </summary>
    public async Task<IReadOnlyList<AnalysisYear>?> YearsAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        var thisYear = TimesheetRules.LocalDay(time.GetUtcNow(), zone).Year;
        var occurred = await db.SeriousOccurrences.AsNoTracking()
            .Where(o => o.CentreId == centreId)
            .Select(o => o.OccurredAtUtc)
            .ToListAsync(cancellationToken);
        var counts = occurred.GroupBy(o => TimesheetRules.LocalDay(o, zone).Year).ToDictionary(g => g.Key, g => g.Count());
        return counts.Keys.Append(thisYear).Distinct().OrderByDescending(y => y)
            .Select(y => new AnalysisYear(y, counts.GetValueOrDefault(y)))
            .ToList();
    }

    /// <summary>A year's analysis; null when the centre isn't the person's to manage.</summary>
    public async Task<YearAnalysis?> AnalysisAsync(Guid centreId, int year, CancellationToken cancellationToken = default)
    {
        if (year is < 2000 or > 2200)
        {
            return null;
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return null;
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        // A day either side, then the local day decides.
        var from = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(-1);
        var until = new DateTimeOffset(year + 1, 1, 1, 0, 0, 0, TimeSpan.Zero).AddDays(1);
        var rows = await db.SeriousOccurrences.AsNoTracking()
            .Where(o => o.CentreId == centreId && o.OccurredAtUtc >= from && o.OccurredAtUtc < until)
            .OrderBy(o => o.OccurredAtUtc)
            .ToListAsync(cancellationToken);
        rows = rows.Where(o => TimesheetRules.LocalDay(o.OccurredAtUtc, zone).Year == year).ToList();
        var ids = rows.Select(o => o.Id).ToList();
        var steps = await db.SeriousOccurrenceSteps.AsNoTracking()
            .Where(s => ids.Contains(s.SeriousOccurrenceId)
                && (s.Kind == SeriousOccurrenceStepKind.MinistryReported || s.Kind == SeriousOccurrenceStepKind.Update))
            .OrderBy(s => s.DoneAtUtc)
            .ToListAsync(cancellationToken);
        var occurrences = rows.Select(o =>
        {
            var local = TimeZoneInfo.ConvertTime(o.OccurredAtUtc, zone).DateTime;
            return new AnalysedOccurrence(o.Id, o.Category, o.Subcategory, DateOnly.FromDateTime(local), new TimeOnly(local.Hour, local.Minute),
                o.AwareAtUtc,
                steps.FirstOrDefault(s => s.SeriousOccurrenceId == o.Id && s.Kind == SeriousOccurrenceStepKind.MinistryReported)?.DoneAtUtc,
                o.WhatHappened, o.ActionTaken,
                steps.Where(s => s.SeriousOccurrenceId == o.Id && s.Kind == SeriousOccurrenceStepKind.Update && s.Note is not null).Select(s => s.Note!).ToList());
        }).ToList();
        var analyses = await db.SeriousOccurrenceAnalyses.AsNoTracking()
            .Where(a => a.CentreId == centreId && a.Year == year)
            .OrderByDescending(a => a.PreparedAtUtc)
            .Select(a => new AnalysisRow(a.Id, a.Patterns, a.Actions, a.PreparedAtUtc, a.PreparedByName))
            .ToListAsync(cancellationToken);
        return new YearAnalysis(centre.Id, centre.Name, centre.TimeZoneId, year, occurrences, OccurrenceAnalysisRules.Summarise(occurrences),
            analyses.FirstOrDefault(), analyses.Skip(1).ToList());
    }

    /// <summary>Saves the director's analysis of a year; a new one replaces it and the earlier is kept. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> SaveAsync(Guid centreId, int year, AnalysisInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var centre = await CentreAsync(db, centreId, cancellationToken);
        if (centre is null)
        {
            return [Words.Of(CentreNotFound)];
        }
        var zone = CentreTime.Zone(centre.TimeZoneId);
        if (year < 2000 || year > TimesheetRules.LocalDay(time.GetUtcNow(), zone).Year)
        {
            return [Words.Of("Choose this year or an earlier one.")];
        }
        var problems = OccurrenceAnalysisRules.Check(input);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.SeriousOccurrenceAnalyses.Add(new SeriousOccurrenceAnalysis
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            Year = year,
            Patterns = input.Patterns!.Trim(),
            Actions = input.Actions!.Trim(),
            PreparedAtUtc = time.GetUtcNow(),
            PreparedByName = NameOf(),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>The year's analysis as a PDF for the program adviser; null when not the person's.</summary>
    public async Task<IncidentPdfFile?> PdfAsync(Guid centreId, int year, CancellationToken cancellationToken = default)
    {
        var analysis = await AnalysisAsync(centreId, year, cancellationToken);
        if (analysis is null)
        {
            return null;
        }
        var content = IncidentPdfMaker.Make(OccurrenceAnalysisRules.Parts(analysis), Words.Of("Serious occurrences in {0}", year), analysis.CentreName,
            time.GetUtcNow(), Words.Of("{0}, serious occurrences in {1}", analysis.CentreName, year));
        return new IncidentPdfFile(content, $"serious-occurrences-{year}.pdf");
    }

    private sealed record CentreRow(Guid Id, Guid OrganisationId, string Name, string TimeZoneId, string Province);

    /// <summary>The centre, when it is the person's to manage and in a province with serious occurrences.</summary>
    private async Task<CentreRow?> CentreAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreRow(c.Id, c.OrganisationId, c.Name, c.TimeZoneId, c.Province))
            .SingleOrDefaultAsync(cancellationToken);
        return centre is not null && SeriousOccurrenceRules.AppliesIn(centre.Province) && StaffAccess.CanManage(currentUser.User, centre.Id) ? centre : null;
    }

    private string NameOf()
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= SeriousOccurrenceAnalysis.MaxNameLength ? name : name[..SeriousOccurrenceAnalysis.MaxNameLength];
    }
}
