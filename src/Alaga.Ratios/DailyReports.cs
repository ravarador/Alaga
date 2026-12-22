using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>
/// What a daily report entry records (Milestone 1.3, task 1; build plan, "1.3 Daily reports").
/// Entries follow the attendance event rules (docs/design/phase-1-spike.md, section 2): the device
/// makes the id, an entry is never edited, and a correction is a new entry that replaces the old
/// one. Stored by name.
/// </summary>
public enum ReportEntryKind
{
    /// <summary>A meal or snack, and how much of it was eaten.</summary>
    Meal,

    /// <summary>A drink, and how much, in millilitres.</summary>
    Drink,

    /// <summary>A nap: when the child fell asleep and, once they wake, when they woke.</summary>
    Nap,

    /// <summary>A diaper change.</summary>
    Diaper,

    /// <summary>A visit to the toilet.</summary>
    Toilet,

    /// <summary>How the child seems.</summary>
    Mood,

    /// <summary>Something the child did.</summary>
    Activity,

    /// <summary>A temperature taken, or a health note.</summary>
    Health,

    /// <summary>A note for the family.</summary>
    Note,

    /// <summary>Something the family should bring, such as diapers running low.</summary>
    SupplyAlert,

    /// <summary>Takes out an entry made by mistake.</summary>
    Removed,

    /// <summary>
    /// A direct look at a sleeping child (Milestone 1.6, task 3), with an infant's sleep position.
    /// A safety record for the centre: it isn't in the family's report.
    /// </summary>
    SleepCheck,
}

/// <summary>How a sleeping child was lying when checked.</summary>
public enum SleepPosition
{
    Back,
    Side,
    Front,
}

public enum MealKind
{
    Breakfast,
    MorningSnack,
    Lunch,
    AfternoonSnack,
    Dinner,
}

/// <summary>How much of a meal was eaten.</summary>
public enum AmountEaten
{
    None,
    Little,
    Half,
    Most,
    All,
}

/// <summary>What a diaper change or toilet visit found.</summary>
public enum BathroomResult
{
    /// <summary>A diaper that was dry.</summary>
    Dry,

    Wet,

    BowelMovement,

    WetAndBowelMovement,

    /// <summary>On the toilet, nothing came.</summary>
    Tried,

    /// <summary>An accident, not on the toilet.</summary>
    Accident,
}

public enum Mood
{
    Happy,
    Calm,
    Tired,
    Fussy,
    Upset,
}

/// <summary>What a supply alert asks the family to bring.</summary>
public enum Supply
{
    Diapers,
    Wipes,
    Cream,
    Formula,
    Clothes,
    Other,
}

/// <summary>
/// One daily report entry for one child. Each kind carries what it needs and nothing else
/// (<see cref="ReportEntryRules.Check"/>).
/// </summary>
/// <param name="OccurredAtUtc">When it was recorded, by the device's clock.</param>
/// <param name="ReceivedAtUtc">When the server stored it: breaks ties between entries with the same time.</param>
/// <param name="ReplacesEntryId">The entry this one corrects, or for <see cref="ReportEntryKind.Removed"/> takes out.</param>
/// <param name="Text">The food, the drink, the activity, the note; or a health or supply note.</param>
/// <param name="StartedAtUtc">For a nap, when the child fell asleep.</param>
/// <param name="EndedAtUtc">For a nap, when the child woke, once they have.</param>
/// <param name="RecordedBy">Who recorded it, for the report.</param>
/// <param name="Position">For a sleep check, how the child was lying.</param>
public sealed record ReportEntryRecord(
    Guid Id,
    Guid ChildId,
    ReportEntryKind Kind,
    DateTimeOffset OccurredAtUtc,
    DateTimeOffset ReceivedAtUtc,
    Guid? ReplacesEntryId = null,
    MealKind? Meal = null,
    AmountEaten? Eaten = null,
    string? Text = null,
    int? AmountMl = null,
    DateTimeOffset? StartedAtUtc = null,
    DateTimeOffset? EndedAtUtc = null,
    BathroomResult? Bathroom = null,
    Mood? Mood = null,
    decimal? TemperatureC = null,
    Supply? Supply = null,
    string? RecordedBy = null,
    SleepPosition? Position = null)
{
    /// <summary>When the entry sits in the day: a nap when it started, everything else when it was recorded.</summary>
    public DateTimeOffset ShownAtUtc => Kind == ReportEntryKind.Nap && StartedAtUtc is { } started ? started : OccurredAtUtc;
}

/// <summary>
/// The shape of a report entry, checked the same way on the device and on the server. The limits
/// on amounts and temperatures catch typing mistakes; they are this app's, not a regulation's.
/// </summary>
public static class ReportEntryRules
{
    public const int MaxTextLength = 500;

    public const int MaxDrinkMl = 2000;

    /// <summary>The lowest and highest temperature taken that the report accepts, in °C.</summary>
    public const decimal MinTemperatureC = 34.0m;

    public const decimal MaxTemperatureC = 43.0m;

    /// <summary>The longest nap the report accepts: longer is almost surely a mistyped time.</summary>
    public static readonly TimeSpan MaxNap = TimeSpan.FromHours(6);

    /// <summary>What a diaper change can find.</summary>
    public static readonly IReadOnlySet<BathroomResult> DiaperResults =
        new HashSet<BathroomResult> { BathroomResult.Dry, BathroomResult.Wet, BathroomResult.BowelMovement, BathroomResult.WetAndBowelMovement };

    /// <summary>What a toilet visit can find.</summary>
    public static readonly IReadOnlySet<BathroomResult> ToiletResults =
        new HashSet<BathroomResult> { BathroomResult.Wet, BathroomResult.BowelMovement, BathroomResult.WetAndBowelMovement, BathroomResult.Tried, BathroomResult.Accident };

    /// <summary>What is wrong with an entry, in words for the educator, or null when it can be stored.</summary>
    public static string? Check(ReportEntryRecord entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Id == Guid.Empty)
        {
            return Words.Of("The entry has no id.");
        }
        if (entry.Text is { Length: > MaxTextLength })
        {
            return Words.Of("The text is longer than {0} characters.", MaxTextLength);
        }
        if (entry.Text is { } text && string.IsNullOrWhiteSpace(text))
        {
            return Words.Of("The text is empty.");
        }
        if (entry.ReplacesEntryId == entry.Id)
        {
            return Words.Of("An entry can't replace itself.");
        }

        var has = new Fields(entry);
        return entry.Kind switch
        {
            ReportEntryKind.Meal => has.Only(Field.Meal | Field.Eaten | Field.Text) ?? (entry.Meal is null || entry.Eaten is null
                ? Words.Of("A meal needs which meal it was and how much was eaten.")
                : null),
            ReportEntryKind.Drink => has.Only(Field.AmountMl | Field.Text) ?? entry.AmountMl switch
            {
                null => Words.Of("A drink needs how much, in millilitres."),
                < 1 or > MaxDrinkMl => Words.Of("A drink is between 1 and {0} ml.", MaxDrinkMl),
                _ => null,
            },
            ReportEntryKind.Nap => has.Only(Field.Started | Field.Ended) ?? CheckNap(entry),
            ReportEntryKind.Diaper => has.Only(Field.Bathroom) ?? (entry.Bathroom is { } diaper && DiaperResults.Contains(diaper)
                ? null
                : Words.Of("A diaper change needs what it found: dry, wet, a bowel movement, or both.")),
            ReportEntryKind.Toilet => has.Only(Field.Bathroom) ?? (entry.Bathroom is { } toilet && ToiletResults.Contains(toilet)
                ? null
                : Words.Of("A toilet visit needs what happened: wet, a bowel movement, both, tried, or an accident.")),
            ReportEntryKind.Mood => has.Only(Field.Mood) ?? (entry.Mood is null ? Words.Of("A mood entry needs the mood.") : null),
            ReportEntryKind.Activity => has.Only(Field.Text) ?? (entry.Text is null ? Words.Of("An activity needs what the child did.") : null),
            ReportEntryKind.Health => has.Only(Field.Temperature | Field.Text) ?? CheckHealth(entry),
            ReportEntryKind.Note => has.Only(Field.Text) ?? (entry.Text is null ? Words.Of("A note needs its text.") : null),
            ReportEntryKind.SupplyAlert => has.Only(Field.Supply | Field.Text) ?? entry.Supply switch
            {
                null => Words.Of("A supply alert needs what to bring."),
                Supply.Other when entry.Text is null => Words.Of("Say what to bring."),
                _ => null,
            },
            // A removal may say why: a sleep check's must (QA BUG-008, checked by the server, which knows what it takes out).
            ReportEntryKind.Removed => has.Only(Field.Text) ?? (entry.ReplacesEntryId is null ? Words.Of("Say which entry to take out.") : null),
            // A sleep check carries no text; its correction carries why it was corrected (QA BUG-008).
            ReportEntryKind.SleepCheck => entry.ReplacesEntryId is null
                ? has.Only(Field.Position)
                : has.Only(Field.Position | Field.Text) ?? (entry.Text is null ? Words.Of("Say why the sleep check is corrected.") : null),
            _ => Words.Of("Unknown kind of entry."),
        };
    }

    private static string? CheckNap(ReportEntryRecord entry)
    {
        if (entry.StartedAtUtc is not { } started)
        {
            return Words.Of("A nap needs when the child fell asleep.");
        }
        if (entry.EndedAtUtc is { } woke && woke <= started)
        {
            return Words.Of("The child woke before they fell asleep. Check the times.");
        }
        if (started > entry.OccurredAtUtc)
        {
            return Words.Of("A nap can't start later than now.");
        }
        if (entry.EndedAtUtc is { } ended)
        {
            if (ended - started > MaxNap)
            {
                return Words.Of("A nap of more than {0:0} hours is almost surely a mistyped time. Check the times.", MaxNap.TotalHours);
            }
            if (ended > entry.OccurredAtUtc)
            {
                return Words.Of("A nap can't end later than now.");
            }
        }
        return null;
    }

    private static string? CheckHealth(ReportEntryRecord entry) => entry.TemperatureC switch
    {
        null when entry.Text is null => Words.Of("A health entry needs a temperature or a note."),
        < MinTemperatureC or > MaxTemperatureC => Words.Of("A temperature is between {0:0.0} and {1:0.0} °C. Check it was typed right.", MinTemperatureC, MaxTemperatureC),
        _ => null,
    };

    [Flags]
    private enum Field
    {
        None = 0,
        Meal = 1,
        Eaten = 2,
        Text = 4,
        AmountMl = 8,
        Started = 16,
        Ended = 32,
        Bathroom = 64,
        Mood = 128,
        Temperature = 256,
        Supply = 512,
        Position = 1024,
    }

    private readonly struct Fields(ReportEntryRecord entry)
    {
        private Field Present =>
            (entry.Meal is null ? 0 : Field.Meal)
            | (entry.Eaten is null ? 0 : Field.Eaten)
            | (entry.Text is null ? 0 : Field.Text)
            | (entry.AmountMl is null ? 0 : Field.AmountMl)
            | (entry.StartedAtUtc is null ? 0 : Field.Started)
            | (entry.EndedAtUtc is null ? 0 : Field.Ended)
            | (entry.Bathroom is null ? 0 : Field.Bathroom)
            | (entry.Mood is null ? 0 : Field.Mood)
            | (entry.TemperatureC is null ? 0 : Field.Temperature)
            | (entry.Supply is null ? 0 : Field.Supply)
            | (entry.Position is null ? 0 : Field.Position);

        /// <summary>A refusal when the entry carries anything beyond <paramref name="allowed"/>.</summary>
        public string? Only(Field allowed) =>
            (Present & ~allowed) == 0 ? null : Words.Of("A {0} entry carries something it doesn't use.", Describe(entry.Kind));

        private static string Describe(ReportEntryKind kind) => kind switch
        {
            ReportEntryKind.SupplyAlert => "supply alert",
            ReportEntryKind.Removed => "removal",
            ReportEntryKind.SleepCheck => "sleep check",
            _ => kind.ToString().ToLowerInvariant(),
        };
    }
}

/// <summary>
/// A child's report as it stands: the entries in the order they happened, with each correction in
/// place of the entry it replaces and removed entries taken out. When two devices correct the same
/// entry, the later correction stands. A correction keeps the time it was made, which the rules
/// check against (a nap can't end later than when it was recorded), but in the report it stands at
/// the time of the entry it corrects: lunch corrected at 3 pm is still lunch at noon.
/// </summary>
public static class DailyReport
{
    public static IReadOnlyList<ReportEntryRecord> Current(IEnumerable<ReportEntryRecord> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var all = entries.ToList();
        var byId = all.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        var hidden = new HashSet<Guid>();
        foreach (var corrections in all.Where(e => e.ReplacesEntryId is not null).GroupBy(e => e.ReplacesEntryId!.Value))
        {
            hidden.Add(corrections.Key);
            // Only the last correction of an entry stands; a removal always does.
            var ordered = corrections.OrderBy(e => e.OccurredAtUtc).ThenBy(e => e.ReceivedAtUtc).ThenBy(e => e.Id).ToList();
            var standing = ordered.LastOrDefault(e => e.Kind == ReportEntryKind.Removed) ?? ordered[^1];
            hidden.UnionWith(ordered.Where(e => e != standing).Select(e => e.Id));
        }

        return all
            .Where(e => e.Kind != ReportEntryKind.Removed && !hidden.Contains(e.Id))
            .Select(e => (Entry: e, First: FirstOf(e, byId)))
            .Select(x => (Entry: x.Entry.ReplacesEntryId is null ? x.Entry : x.Entry with { OccurredAtUtc = x.First.OccurredAtUtc }, x.First))
            .OrderBy(x => x.Entry.ShownAtUtc).ThenBy(x => x.First.ReceivedAtUtc).ThenBy(x => x.First.Id)
            .Select(x => x.Entry)
            .ToList();
    }

    /// <summary>
    /// The report as the family sees it, on their page and by email: <see cref="Current"/> without
    /// sleep checks, which are the centre's safety record (Milestone 1.6, task 3).
    /// </summary>
    public static IReadOnlyList<ReportEntryRecord> ForFamily(IEnumerable<ReportEntryRecord> entries) =>
        Current(entries).Where(e => e.Kind != ReportEntryKind.SleepCheck).ToList();

    /// <summary>The entry a chain of corrections started from, as far back as the entries given go.</summary>
    private static ReportEntryRecord FirstOf(ReportEntryRecord entry, Dictionary<Guid, ReportEntryRecord> byId)
    {
        var seen = new HashSet<Guid> { entry.Id };
        while (entry.ReplacesEntryId is { } replaced && byId.TryGetValue(replaced, out var earlier) && seen.Add(earlier.Id))
        {
            entry = earlier;
        }
        return entry;
    }
}
