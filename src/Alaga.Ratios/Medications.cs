using System.Globalization;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// A guardian's written authorization for the centre to give their child a medication (Milestone
/// 1.6, task 4), as the family's form sends it: the medication, the amount, the times of day to give
/// it and the dates it covers.
/// </summary>
/// <remarks>
/// O. Reg. 137/15, s. 40(1)(d), read on e-Laws on Dec 5, 2026: a drug or medication is given to a
/// child only where a parent gives written authorization, with "a schedule that sets out the times
/// the drug or medication is to be given and amounts to be administered". So an authorization always
/// has at least one time and an amount; "as needed" isn't offered.
/// </remarks>
/// <param name="Medication">The medication's name, as on the pharmacy label, for example "Amoxicillin 250 mg/5 mL".</param>
/// <param name="Amount">How much to give each time, for example "5 mL".</param>
/// <param name="Times">The times of day to give it, in the centre's local time.</param>
/// <param name="Instructions">Anything else staff should know, for example "with food"; optional.</param>
/// <param name="StartsOn">The first day it may be given, in the centre's calendar.</param>
/// <param name="EndsOn">The last day it may be given.</param>
public sealed record MedicationAuthorizationInput(
    string Medication, string Amount, IReadOnlyList<TimeOnly> Times, string? Instructions, DateOnly StartsOn, DateOnly EndsOn);

/// <summary>
/// The shape of a medication authorization. The lengths, the number of times a day and how long one
/// may run are this app's limits, to catch typing mistakes, not a regulation's.
/// </summary>
public static class MedicationRules
{
    public const int MaxMedicationLength = 200;

    public const int MaxAmountLength = 100;

    public const int MaxInstructionsLength = 1000;

    /// <summary>The most times a day one authorization lists.</summary>
    public const int MaxTimes = 4;

    /// <summary>The longest one authorization may run, first day to last, in days.</summary>
    public const int MaxDays = 366;

    /// <summary>The authorization with its text trimmed, its times in order without repeats, and empty instructions taken out.</summary>
    public static MedicationAuthorizationInput Tidy(MedicationAuthorizationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input with
        {
            Medication = input.Medication?.Trim() ?? "",
            Amount = input.Amount?.Trim() ?? "",
            Times = (input.Times ?? []).Select(t => new TimeOnly(t.Hour, t.Minute)).Distinct().Order().ToList(),
            Instructions = string.IsNullOrWhiteSpace(input.Instructions) ? null : input.Instructions.Trim(),
        };
    }

    /// <summary>
    /// What is wrong with an authorization, in words for the guardian, or null when it can be stored.
    /// <paramref name="today"/> is the centre's day. Check it tidied.
    /// </summary>
    public static string? Check(MedicationAuthorizationInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrWhiteSpace(input.Medication))
        {
            return Words.Of("Say which medication, as on its label.");
        }
        if (input.Medication.Length > MaxMedicationLength)
        {
            return Words.Of("The medication's name is longer than {0} characters.", MaxMedicationLength);
        }
        if (string.IsNullOrWhiteSpace(input.Amount))
        {
            return Words.Of("Say how much to give each time, for example 5 mL.");
        }
        if (input.Amount.Length > MaxAmountLength)
        {
            return Words.Of("The amount is longer than {0} characters.", MaxAmountLength);
        }
        if (input.Times.Count == 0)
        {
            return Words.Of("Give at least one time of day to give it.");
        }
        if (input.Times.Count > MaxTimes)
        {
            return Words.Of("Give at most {0} times a day.", MaxTimes);
        }
        if (input.Instructions is { Length: > MaxInstructionsLength })
        {
            return Words.Of("The instructions are longer than {0} characters.", MaxInstructionsLength);
        }
        if (input.StartsOn < today)
        {
            return Words.Of("The first day can't be in the past.");
        }
        if (input.EndsOn < input.StartsOn)
        {
            return Words.Of("The last day can't be before the first day.");
        }
        if (input.EndsOn.DayNumber - input.StartsOn.DayNumber + 1 > MaxDays)
        {
            return Words.Of("An authorization covers at most {0} days. Give a new one after that.", MaxDays);
        }
        return null;
    }

    /// <summary>The times as stored: "09:00,13:30".</summary>
    public static string FormatTimes(IEnumerable<TimeOnly> times) =>
        string.Join(",", times.Select(t => t.ToString("HH:mm", CultureInfo.InvariantCulture)));

    /// <summary>The times as stored, read back.</summary>
    public static IReadOnlyList<TimeOnly> ParseTimes(string? stored) =>
        string.IsNullOrWhiteSpace(stored)
            ? []
            : stored.Split(',').Select(t => TimeOnly.ParseExact(t, "HH:mm", CultureInfo.InvariantCulture)).ToList();

    /// <summary>"9:00 AM and 1:30 PM", for people.</summary>
    public static string TimesText(IReadOnlyList<TimeOnly> times)
    {
        ArgumentNullException.ThrowIfNull(times);
        var words = times.Select(t => Dates.Format(t, "h:mm tt")).ToList();
        return words.Count switch
        {
            0 => Words.Of("no times"),
            1 => words[0],
            _ => Words.Of("{0} and {1}", string.Join(", ", words[..^1]), words[^1]),
        };
    }

    /// <summary>"December 7 to 14, 2026", "December 28, 2026 to January 4, 2027", or one day.</summary>
    public static string DatesText(DateOnly startsOn, DateOnly endsOn)
    {
        if (startsOn == endsOn)
        {
            return Dates.Format(startsOn, "MMMM d, yyyy");
        }
        if (startsOn.Year != endsOn.Year)
        {
            return Words.Of("{0} to {1}", Dates.Format(startsOn, "MMMM d, yyyy"), Dates.Format(endsOn, "MMMM d, yyyy"));
        }
        // In French the month comes after the day, so a range in one month reads "du 7 au 14 décembre 2026".
        if (startsOn.Month == endsOn.Month && !Dates.IsFrench)
        {
            return Words.Of("{0} to {1}", Dates.Format(startsOn, "MMMM d"), endsOn.ToString("d, yyyy", CultureInfo.InvariantCulture));
        }
        return Words.Of("{0} to {1}", Dates.Format(startsOn, "MMMM d"), Dates.Format(endsOn, "MMMM d, yyyy"));
    }

    /// <summary>Whether an authorization lets staff give the medication on <paramref name="day"/>: within its dates and not ended.</summary>
    public static bool CoversDay(DateOnly startsOn, DateOnly endsOn, bool ended, DateOnly day) =>
        !ended && day >= startsOn && day <= endsOn;
}

/// <summary>
/// One dose given to a child, as the tablet sends it (Milestone 1.6, task 5): against one of the
/// child's medication authorizations, which says the medication and the amount. The device makes
/// <paramref name="Id"/> and keeps it while it retries, so sending twice is safe.
/// </summary>
/// <param name="GivenAtUtc">When it was given.</param>
/// <param name="Note">Anything staff should add, for example "Spat some out"; optional.</param>
/// <param name="RecordedBy">Who gave it, as the screens show it.</param>
public sealed record MedicationDoseRecord(
    Guid Id, Guid ChildId, Guid AuthorizationId, DateTimeOffset GivenAtUtc, string? Note = null, string? RecordedBy = null);

/// <summary>The shape of a dose, checked the same way on the tablet and on the server.</summary>
public static class MedicationDoseRules
{
    public const int MaxNoteLength = 500;

    /// <summary>The dose with its note trimmed, an empty note taken out, and its time in UTC.</summary>
    public static MedicationDoseRecord Tidy(MedicationDoseRecord dose)
    {
        ArgumentNullException.ThrowIfNull(dose);
        return dose with
        {
            GivenAtUtc = dose.GivenAtUtc.ToUniversalTime(),
            Note = string.IsNullOrWhiteSpace(dose.Note) ? null : dose.Note.Trim(),
        };
    }

    /// <summary>What is wrong with a dose's own shape, or null. Whether it is authorized is the server's to say. Check it tidied.</summary>
    public static string? Check(MedicationDoseRecord dose)
    {
        ArgumentNullException.ThrowIfNull(dose);
        if (dose.Id == Guid.Empty)
        {
            return Words.Of("The dose has no id.");
        }
        if (dose.AuthorizationId == Guid.Empty)
        {
            return Words.Of("Choose which medication was given.");
        }
        return dose.Note is { Length: > MaxNoteLength } ? Words.Of("The note is longer than {0} characters.", MaxNoteLength) : null;
    }
}
