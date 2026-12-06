using System.Globalization;
using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Reports;

/// <summary>
/// Daily report entries in words, the same on the tablet, the parent's page, the email and the
/// audit log (Milestone 1.3). Times are shown in the centre's time zone. In the language shown
/// now (Milestone 4.4): English is the key of each French text.
/// </summary>
public static class ReportWords
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

    /// <summary>The kind of entry, for a heading or a button: "Meal", "Supply alert".</summary>
    public static string Kind(ReportEntryKind kind) => kind switch
    {
        ReportEntryKind.Meal => Words.Of("Meal"),
        ReportEntryKind.Drink => Words.Of("Drink"),
        ReportEntryKind.Nap => Words.Of("Nap"),
        ReportEntryKind.Diaper => Words.Of("Diaper"),
        ReportEntryKind.Toilet => Words.Of("Toilet"),
        ReportEntryKind.Mood => Words.Of("Mood"),
        ReportEntryKind.Activity => Words.Of("Activity"),
        ReportEntryKind.Health => Words.Of("Health"),
        ReportEntryKind.Note => Words.Of("Note"),
        ReportEntryKind.SupplyAlert => Words.Of("Supply alert"),
        ReportEntryKind.Removed => Words.Of("Removed"),
        ReportEntryKind.SleepCheck => Words.Of("Sleep check"),
        _ => kind.ToString(),
    };

    public static string Meal(MealKind meal) => meal switch
    {
        MealKind.Breakfast => Words.Of("Breakfast"),
        MealKind.MorningSnack => Words.Of("Morning snack"),
        MealKind.Lunch => Words.Of("Lunch"),
        MealKind.AfternoonSnack => Words.Of("Afternoon snack"),
        MealKind.Dinner => Words.Of("Dinner"),
        _ => meal.ToString(),
    };

    public static string Eaten(AmountEaten eaten) => eaten switch
    {
        AmountEaten.None => Words.Of("[amount eaten] none"),
        AmountEaten.Little => Words.Of("a little"),
        AmountEaten.Half => Words.Of("half"),
        AmountEaten.Most => Words.Of("most"),
        AmountEaten.All => Words.Of("all"),
        _ => eaten.ToString(),
    };

    public static string Bathroom(BathroomResult result) => result switch
    {
        BathroomResult.Dry => Words.Of("dry"),
        BathroomResult.Wet => Words.Of("wet"),
        BathroomResult.BowelMovement => Words.Of("bowel movement"),
        BathroomResult.WetAndBowelMovement => Words.Of("wet and bowel movement"),
        BathroomResult.Tried => Words.Of("tried"),
        BathroomResult.Accident => Words.Of("accident"),
        _ => result.ToString(),
    };

    public static string Mood(Mood mood) => mood switch
    {
        Ratios.Mood.Happy => Words.Of("happy"),
        Ratios.Mood.Calm => Words.Of("calm"),
        Ratios.Mood.Tired => Words.Of("tired"),
        Ratios.Mood.Fussy => Words.Of("fussy"),
        Ratios.Mood.Upset => Words.Of("upset"),
        _ => mood.ToString().ToLowerInvariant(),
    };

    /// <summary>How a sleeping child was lying: "on their back".</summary>
    public static string Position(SleepPosition position) => position switch
    {
        SleepPosition.Back => Words.Of("on their back"),
        SleepPosition.Side => Words.Of("on their side"),
        SleepPosition.Front => Words.Of("on their front"),
        _ => position.ToString(),
    };

    public static string Supply(Supply supply) => supply switch
    {
        Ratios.Supply.Diapers => Words.Of("diapers"),
        Ratios.Supply.Wipes => Words.Of("wipes"),
        Ratios.Supply.Cream => Words.Of("diaper cream"),
        Ratios.Supply.Formula => Words.Of("formula"),
        Ratios.Supply.Clothes => Words.Of("a change of clothes"),
        _ => Words.Of("something else"),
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
            ReportEntryKind.Meal => Words.Of("{0}. Ate {1}.",
                entry.Text is { } food
                    ? Words.Of("{0}: {1}", entry.Meal is { } meal ? Meal(meal) : Words.Of("Meal"), food)
                    : entry.Meal is { } mealOnly ? Meal(mealOnly) : Words.Of("Meal"),
                entry.Eaten is { } eaten ? Eaten(eaten) : Words.Of("an unknown amount")),
            ReportEntryKind.Drink => entry.Text is { } drink
                ? Words.Of("Drank {0} ml of {1}.", entry.AmountMl, drink)
                : Words.Of("Drank {0} ml.", entry.AmountMl),
            ReportEntryKind.Nap => entry switch
            {
                { StartedAtUtc: { } started, EndedAtUtc: { } ended } =>
                    Words.Of("Napped {0} to {1} ({2}).", Time(started, zone), Time(ended, zone), Length(ended - started)),
                { StartedAtUtc: { } asleep } => Words.Of("Asleep since {0}.", Time(asleep, zone)),
                _ => Words.Of("Nap."),
            },
            ReportEntryKind.Diaper => Words.Of("Diaper: {0}.", entry.Bathroom is { } diaper ? Bathroom(diaper) : Words.Of("changed")),
            ReportEntryKind.Toilet => Words.Of("Toilet: {0}.", entry.Bathroom is { } toilet ? Bathroom(toilet) : Words.Of("visit")),
            ReportEntryKind.Mood => Words.Of("Mood: {0}.", entry.Mood is { } mood ? Mood(mood) : Words.Of("noted")),
            ReportEntryKind.Activity => Words.Of("Activity: {0}", entry.Text),
            ReportEntryKind.Health => string.Join(" ", new[]
            {
                entry.TemperatureC is { } temperature
                    ? Words.Of("Temperature {0} °C.", temperature.ToString("0.0", Dates.IsFrench ? Dates.French : Culture))
                    : null,
                entry.Text,
            }.OfType<string>()),
            ReportEntryKind.Note => entry.Text ?? Words.Of("Note."),
            ReportEntryKind.SupplyAlert =>
                Words.Of("Please bring {0}.", entry.Supply is Ratios.Supply.Other or null ? entry.Text : Supply(entry.Supply.Value)) +
                (entry.Supply is not (Ratios.Supply.Other or null) && entry.Text is { } supplyNote ? $" {supplyNote}" : ""),
            ReportEntryKind.Removed => Words.Of("Entry removed."),
            ReportEntryKind.SleepCheck => entry.Position is { } position ? Words.Of("Sleep check: {0}.", Position(position)) : Words.Of("Sleep check."),
            _ => entry.Kind.ToString(),
        };
    }

    /// <summary>A local time of day, for example "1:05 PM".</summary>
    public static string Time(DateTimeOffset utc, TimeZoneInfo zone) =>
        Dates.Format(TimeZoneInfo.ConvertTime(utc, zone), "h:mm tt");

    /// <summary>A length of time to the minute, for example "1 h 30 min" or "45 min".</summary>
    public static string Length(TimeSpan length)
    {
        var minutes = (int)Math.Round(length.TotalMinutes);
        return minutes >= 60
            ? $"{minutes / 60} h{(minutes % 60 == 0 ? "" : $" {minutes % 60} min")}"
            : $"{minutes} min";
    }
}
