using System.Globalization;
using Alaga.Data;
using Alaga.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Alaga.Ratios.Localization;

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
        ImmunizationAlert.Missing => Words.Of("No immunization record"),
        ImmunizationAlert.Overdue => Words.Of("Immunization record overdue"),
        ImmunizationAlert.DueSoon => Words.Of("Immunization record due soon"),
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
/// <para>
/// Alberta asks for less: a child's record holds the health information the parent gives, "including
/// the child's immunizations and allergies, if any" (Alta. Reg. 143/2008, Schedule 1, s. 22(1)(g), read
/// Dec 22, 2026 in a copy current to September 30, 2025). So there nothing is missing or overdue, and
/// there are no exemptions to record.
/// </para>
/// </summary>
public static class ImmunizationRules
{
    /// <summary>Whether a child in the province needs a record or an exemption before they start, kept up to date: in Ontario (s. 35).</summary>
    public static bool IsRequired(string province) => province == Provinces.Ontario;

    /// <summary>What a centre in the province records: the exemptions, and attending school, answer Ontario's s. 35.</summary>
    public static IReadOnlyList<ImmunizationStatus> StatusesIn(string province) =>
        IsRequired(province) ? Enum.GetValues<ImmunizationStatus>() : [ImmunizationStatus.Record];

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
        ImmunizationStatus.Record => Words.Of("Immunization record"),
        ImmunizationStatus.MedicalExemption => Words.Of("Medical exemption"),
        ImmunizationStatus.ConscienceExemption => Words.Of("Exemption for conscience or religious belief"),
        ImmunizationStatus.AttendsSchool => Words.Of("Attends school"),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    /// <summary>The day of the routine visit after the day a record was received, or null when the 4-year visit has passed. Ontario's schedule, so for its centres only.</summary>
    public static DateOnly? SuggestedNextDue(DateOnly dateOfBirth, DateOnly receivedOn) =>
        VisitAgesInMonths.Select(months => dateOfBirth.AddMonths(months)).Cast<DateOnly?>().FirstOrDefault(day => day > receivedOn);

    /// <summary>What is wrong with a record to save, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(
        ImmunizationStatus status, DateOnly? receivedOn, DateOnly? nextDueOn, string? note, DateOnly today, string province)
    {
        var problems = new List<string>();
        if (!StatusesIn(province).Contains(status))
        {
            problems.Add(Words.Of("Choose what the centre received."));
        }
        if (receivedOn is null)
        {
            problems.Add(Words.Of("Enter the day the centre received it."));
        }
        else if (receivedOn > today)
        {
            problems.Add(Words.Of("The day received can't be in the future."));
        }
        if (nextDueOn is not null && !IsRequired(province))
        {
            problems.Add(Words.Of("Leave the update's day empty: none is due here."));
        }
        else if (nextDueOn is not null && status != ImmunizationStatus.Record)
        {
            problems.Add(Words.Of("Only an immunization record has an update due."));
        }
        else if (nextDueOn is { } due && receivedOn is { } received && due <= received)
        {
            problems.Add(Words.Of("The updated record must be due after the day received."));
        }
        if (note?.Trim().Length > ImmunizationRecord.MaxNoteLength)
        {
            problems.Add(Words.Of("The note can be at most {0} characters.", ImmunizationRecord.MaxNoteLength));
        }
        return problems;
    }

    /// <summary>A child's state from their latest record, if any, their first day, today and the centre's province.</summary>
    public static ImmunizationState StateOf(ImmunizationRow? latest, DateOnly? startDate, DateOnly today, string province)
    {
        if (!IsRequired(province))
        {
            return new(ImmunizationAlert.None, latest is null
                ? Words.Of("Nothing on file. A child's record holds the immunization information the family gives, if any (Alta. Reg. 143/2008, Schedule 1, s. 22(1)(g)).")
                : Words.Of("{0} received {1}.", Describe(latest.Status), Day(latest.ReceivedOn)));
        }
        if (latest is null)
        {
            if (startDate is { } start && start > today)
            {
                return new(start.DayNumber - today.DayNumber <= DueSoonDays ? ImmunizationAlert.DueSoon : ImmunizationAlert.None,
                    Words.Of("No immunization record or exemption yet: needed before the first day, {0}.", Day(start)));
            }
            return new(ImmunizationAlert.Missing,
                Words.Of("No immunization record or exemption on file. O. Reg. 137/15, s. 35 asks for one before a child starts."));
        }
        var received = Day(latest.ReceivedOn);
        return latest.Status switch
        {
            ImmunizationStatus.Record when latest.NextDueOn is { } due && due <= today =>
                new(ImmunizationAlert.Overdue, Words.Of("Updated immunization record overdue since {0}: ask the family for it. Last record received {1}.", Day(due), received)),
            ImmunizationStatus.Record when latest.NextDueOn is { } due && due.DayNumber - today.DayNumber <= DueSoonDays =>
                new(ImmunizationAlert.DueSoon, Words.Of("Updated immunization record due {0}. Last record received {1}.", Day(due), received)),
            ImmunizationStatus.Record when latest.NextDueOn is { } due =>
                new(ImmunizationAlert.None, Words.Of("Immunization record received {0}. Updated record due {1}.", received, Day(due))),
            ImmunizationStatus.Record =>
                new(ImmunizationAlert.None, Words.Of("Immunization record received {0}. No update due before school.", received)),
            ImmunizationStatus.MedicalExemption =>
                new(ImmunizationAlert.None, Words.Of("Medical exemption: the Statement of Medical Exemption was received {0}.", received)),
            ImmunizationStatus.ConscienceExemption =>
                new(ImmunizationAlert.None, Words.Of("Exemption for conscience or religious belief: the statement was received {0}.", received)),
            _ => new(ImmunizationAlert.None, Words.Of("Attends school, so s. 35(1) doesn't apply.")),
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

    private static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");
}
