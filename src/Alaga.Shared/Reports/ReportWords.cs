using System.Globalization;
using Alaga.Ratios;

namespace Alaga.Shared.Reports;

/// <summary>
/// Daily report entries in words, the same on the tablet, the parent's page, the email and the
/// audit log (Milestone 1.3). Times are shown in the centre's time zone.
/// </summary>
public static class ReportWords
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>The kind of entry, for a heading or a button: "Meal", "Supply alert".</summary>
    public static string Kind(ReportEntryKind kind) => kind switch
    {
        ReportEntryKind.Meal => "Meal",
        ReportEntryKind.Drink => "Drink",
        ReportEntryKind.Nap => "Nap",
        ReportEntryKind.Diaper => "Diaper",
        ReportEntryKind.Toilet => "Toilet",
        ReportEntryKind.Mood => "Mood",
        ReportEntryKind.Activity => "Activity",
        ReportEntryKind.Health => "Health",
        ReportEntryKind.Note => "Note",
        ReportEntryKind.SupplyAlert => "Supply alert",
        ReportEntryKind.Removed => "Removed",
        ReportEntryKind.SleepCheck => "Sleep check",
        _ => kind.ToString(),
    };

    public static string Meal(MealKind meal) => meal switch
    {
        MealKind.Breakfast => "Breakfast",
        MealKind.MorningSnack => "Morning snack",
        MealKind.Lunch => "Lunch",
        MealKind.AfternoonSnack => "Afternoon snack",
        MealKind.Dinner => "Dinner",
        _ => meal.ToString(),
    };

    public static string Eaten(AmountEaten eaten) => eaten switch
    {
        AmountEaten.None => "none",
        AmountEaten.Little => "a little",
        AmountEaten.Half => "half",
        AmountEaten.Most => "most",
        AmountEaten.All => "all",
        _ => eaten.ToString(),
    };

    public static string Bathroom(BathroomResult result) => result switch
    {
        BathroomResult.Dry => "dry",
        BathroomResult.Wet => "wet",
        BathroomResult.BowelMovement => "bowel movement",
        BathroomResult.WetAndBowelMovement => "wet and bowel movement",
        BathroomResult.Tried => "tried",
        BathroomResult.Accident => "accident",
        _ => result.ToString(),
    };

    public static string Mood(Mood mood) => mood.ToString().ToLowerInvariant();

    /// <summary>How a sleeping child was lying: "on their back".</summary>
    public static string Position(SleepPosition position) => position switch
    {
        SleepPosition.Back => "on their back",
        SleepPosition.Side => "on their side",
        SleepPosition.Front => "on their front",
        _ => position.ToString(),
    };

    public static string Supply(Supply supply) => supply switch
    {
        Ratios.Supply.Diapers => "diapers",
        Ratios.Supply.Wipes => "wipes",
        Ratios.Supply.Cream => "diaper cream",
        Ratios.Supply.Formula => "formula",
        Ratios.Supply.Clothes => "a change of clothes",
        _ => "something else",
    };

    /// <summary>
    /// One entry in a sentence, for example "Lunch: pasta. Ate most." or "Napped 1:00 PM to
    /// 2:30 PM (1 h 30 min)."
    /// </summary>
    public static string Describe(ReportEntryRecord entry, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(zone);
        return entry.Kind switch
        {
            ReportEntryKind.Meal =>
                $"{(entry.Meal is { } meal ? Meal(meal) : "Meal")}{(entry.Text is { } food ? $": {food}" : "")}. Ate {(entry.Eaten is { } eaten ? Eaten(eaten) : "an unknown amount")}.",
            ReportEntryKind.Drink =>
                $"Drank {entry.AmountMl} ml{(entry.Text is { } drink ? $" of {drink}" : "")}.",
            ReportEntryKind.Nap => entry switch
            {
                { StartedAtUtc: { } started, EndedAtUtc: { } ended } =>
                    $"Napped {Time(started, zone)} to {Time(ended, zone)} ({Length(ended - started)}).",
                { StartedAtUtc: { } asleep } => $"Asleep since {Time(asleep, zone)}.",
                _ => "Nap.",
            },
            ReportEntryKind.Diaper => $"Diaper: {(entry.Bathroom is { } diaper ? Bathroom(diaper) : "changed")}.",
            ReportEntryKind.Toilet => $"Toilet: {(entry.Bathroom is { } toilet ? Bathroom(toilet) : "visit")}.",
            ReportEntryKind.Mood => $"Mood: {(entry.Mood is { } mood ? Mood(mood) : "noted")}.",
            ReportEntryKind.Activity => $"Activity: {entry.Text}",
            ReportEntryKind.Health => string.Join(" ", new[]
            {
                entry.TemperatureC is { } temperature ? $"Temperature {temperature.ToString("0.0", Culture)} °C." : null,
                entry.Text,
            }.OfType<string>()),
            ReportEntryKind.Note => entry.Text ?? "Note.",
            ReportEntryKind.SupplyAlert =>
                $"Please bring {(entry.Supply is Ratios.Supply.Other or null ? entry.Text : Supply(entry.Supply.Value))}." +
                (entry.Supply is not (Ratios.Supply.Other or null) && entry.Text is { } supplyNote ? $" {supplyNote}" : ""),
            ReportEntryKind.Removed => "Entry removed.",
            ReportEntryKind.SleepCheck => entry.Position is { } position ? $"Sleep check: {Position(position)}." : "Sleep check.",
            _ => entry.Kind.ToString(),
        };
    }

    /// <summary>A local time of day, for example "1:05 PM".</summary>
    public static string Time(DateTimeOffset utc, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(utc, zone).ToString("h:mm tt", Culture);

    /// <summary>A length of time to the minute, for example "1 h 30 min" or "45 min".</summary>
    public static string Length(TimeSpan length)
    {
        var minutes = (int)Math.Round(length.TotalMinutes);
        return minutes >= 60
            ? $"{minutes / 60} h{(minutes % 60 == 0 ? "" : $" {minutes % 60} min")}"
            : $"{minutes} min";
    }
}
