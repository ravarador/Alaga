using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Children;

/// <summary>One of a child's immunization records or exemptions, as the child's page shows it.</summary>
public sealed record ImmunizationRow(
    ImmunizationStatus Status, DateOnly ReceivedOn, DateOnly? NextDueOn, string? Note, DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>Whether a child's immunization needs the centre's attention.</summary>
public enum ImmunizationAlert
{
    /// <summary>Nothing to do now.</summary>
    None,

    /// <summary>Due within <see cref="ImmunizationRules.DueSoonDays"/> days: a record before the first day, or an updated one.</summary>
    DueSoon,

    /// <summary>An updated record is past its due day.</summary>
    Overdue,

    /// <summary>A child who has started has no record or exemption at all.</summary>
    Missing,
}

/// <summary>A child's immunization state: the alert, if any, and how it reads.</summary>
public sealed record ImmunizationState(ImmunizationAlert Alert, string Text)
{
    /// <summary>The short flag for lists, or null when there is nothing to flag.</summary>
    public string? Flag => Alert switch
    {
        ImmunizationAlert.Missing => "No immunization record",
        ImmunizationAlert.Overdue => "Immunization record overdue",
        ImmunizationAlert.DueSoon => "Immunization record due soon",
        _ => null,
    };
}

/// <summary>
/// Immunization records and exemptions (Milestone 2.6, task 3). O. Reg. 137/15, s. 35(1) has the
/// licensee ensure that a child who doesn't attend school is immunized as the local medical officer
/// of health directs, before the child is admitted and from time to time after; s. 35(2) and (3)
/// exempt a child whose parent objects on grounds of religion or conscience, or for whom a legally
/// qualified medical practitioner gives medical reasons, on a form the Minister approves (checked on
/// e-Laws, Dec 6, 2026). The regulation sets no dates itself, so the centre enters, from the
/// record, when an updated one is due; Alaga suggests the next visit of Ontario's routine schedule.
/// </summary>
public static class ImmunizationRules
{
    /// <summary>How far ahead a due record shows as "due soon". Alaga's choice, not a rule.</summary>
    public const int DueSoonDays = 30;

    /// <summary>
    /// The ages, in months, of the routine visits for children under school age: 2, 4 and 6 months,
    /// 1 year, 18 months, and 4 to 6 years (counted from 4). Source: ontario.ca, "Ontario's routine
    /// immunization schedule", read Dec 6, 2026; the copy read listed a 15-month visit with no
    /// vaccine, so it is left out. UNVERIFIED against the local medical officer of health's direction,
    /// which s. 35(1) makes the rule: the date is a suggestion the director changes.
    /// </summary>
    public static readonly IReadOnlyList<int> VisitAgesInMonths = [2, 4, 6, 12, 18, 48];

    /// <summary>How each status is called.</summary>
    public static string Describe(ImmunizationStatus status) => status switch
    {
        ImmunizationStatus.Record => "Immunization record",
        ImmunizationStatus.MedicalExemption => "Medical exemption",
        ImmunizationStatus.ConscienceExemption => "Exemption for conscience or religious belief",
        ImmunizationStatus.AttendsSchool => "Attends school",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    /// <summary>The day of the routine visit after the day a record was received, or null when the 4-year visit has passed.</summary>
    public static DateOnly? SuggestedNextDue(DateOnly dateOfBirth, DateOnly receivedOn) =>
        VisitAgesInMonths.Select(months => dateOfBirth.AddMonths(months)).Cast<DateOnly?>().FirstOrDefault(day => day > receivedOn);

    /// <summary>What is wrong with a record to save, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(ImmunizationStatus status, DateOnly? receivedOn, DateOnly? nextDueOn, string? note, DateOnly today)
    {
        var problems = new List<string>();
        if (!Enum.IsDefined(status))
        {
            problems.Add("Choose what the centre received.");
        }
        if (receivedOn is null)
        {
            problems.Add("Enter the day the centre received it.");
        }
        else if (receivedOn > today)
        {
            problems.Add("The day received can't be in the future.");
        }
        if (nextDueOn is not null && status != ImmunizationStatus.Record)
        {
            problems.Add("Only an immunization record has an update due.");
        }
        else if (nextDueOn is { } due && receivedOn is { } received && due <= received)
        {
            problems.Add("The updated record must be due after the day received.");
        }
        if (note?.Trim().Length > ImmunizationRecord.MaxNoteLength)
        {
            problems.Add($"The note can be at most {ImmunizationRecord.MaxNoteLength} characters.");
        }
        return problems;
    }

    /// <summary>A child's state from their latest record, if any, their first day and today.</summary>
    public static ImmunizationState StateOf(ImmunizationRow? latest, DateOnly? startDate, DateOnly today)
    {
        if (latest is null)
        {
            if (startDate is { } start && start > today)
            {
                return new(start.DayNumber - today.DayNumber <= DueSoonDays ? ImmunizationAlert.DueSoon : ImmunizationAlert.None,
                    $"No immunization record or exemption yet: needed before the first day, {Day(start)}.");
            }
            return new(ImmunizationAlert.Missing,
                "No immunization record or exemption on file. O. Reg. 137/15, s. 35 asks for one before a child starts.");
        }
        var received = Day(latest.ReceivedOn);
        return latest.Status switch
        {
            ImmunizationStatus.Record when latest.NextDueOn is { } due && due <= today =>
                new(ImmunizationAlert.Overdue, $"Updated immunization record overdue since {Day(due)}: ask the family for it. Last record received {received}."),
            ImmunizationStatus.Record when latest.NextDueOn is { } due && due.DayNumber - today.DayNumber <= DueSoonDays =>
                new(ImmunizationAlert.DueSoon, $"Updated immunization record due {Day(due)}. Last record received {received}."),
            ImmunizationStatus.Record when latest.NextDueOn is { } due =>
                new(ImmunizationAlert.None, $"Immunization record received {received}. Updated record due {Day(due)}."),
            ImmunizationStatus.Record =>
                new(ImmunizationAlert.None, $"Immunization record received {received}. No update due before school."),
            ImmunizationStatus.MedicalExemption =>
                new(ImmunizationAlert.None, $"Medical exemption: the Statement of Medical Exemption was received {received}."),
            ImmunizationStatus.ConscienceExemption =>
                new(ImmunizationAlert.None, $"Exemption for conscience or religious belief: the statement was received {received}."),
            _ => new(ImmunizationAlert.None, "Attends school, so s. 35(1) doesn't apply."),
        };
    }

    /// <summary>Each child's latest record, among those given.</summary>
    public static async Task<Dictionary<Guid, ImmunizationRow>> LatestAsync(AlagaDbContext db, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.ImmunizationRecords.AsNoTracking()
            .Where(r => childIds.Contains(r.ChildId))
            .Select(r => new { r.ChildId, r.Id, r.Status, r.ReceivedOn, r.NextDueOn, r.Note, r.RecordedAtUtc, r.RecordedByName })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.ChildId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(r => r.RecordedAtUtc).ThenBy(r => r.Id).Select(r => new ImmunizationRow(r.Status, r.ReceivedOn, r.NextDueOn, r.Note, r.RecordedAtUtc, r.RecordedByName)).Last());
    }

    private static string Day(DateOnly day) => day.ToString("MMMM d, yyyy", CultureInfo.InvariantCulture);
}
