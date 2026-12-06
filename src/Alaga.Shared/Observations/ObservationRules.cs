using Alaga.Data.Entities;

namespace Alaga.Shared.Observations;

/// <summary>The rules for an observation (Milestone 3.1, task 1).</summary>
public static class ObservationRules
{
    /// <summary>How far back a photo can be chosen for an observation. Alaga's choice.</summary>
    public const int PhotoDays = 14;

    /// <summary>The longest text, as <c>Observation.MaxTextLength</c> in the data model.</summary>
    public const int MaxTextLength = 2000;

    /// <summary>The four foundations, in the document's order.</summary>
    public static readonly IReadOnlyList<LearningFoundation> Foundations =
        [LearningFoundation.Belonging, LearningFoundation.WellBeing, LearningFoundation.Engagement, LearningFoundation.Expression];

    /// <summary>How a foundation is written.</summary>
    public static string Describe(LearningFoundation foundation) => foundation switch
    {
        LearningFoundation.Belonging => "Belonging",
        LearningFoundation.WellBeing => "Well-being",
        LearningFoundation.Engagement => "Engagement",
        LearningFoundation.Expression => "Expression",
        _ => throw new ArgumentOutOfRangeException(nameof(foundation), foundation, null),
    };

    /// <summary>The foundations an observation shows, in order: "Belonging, Expression".</summary>
    public static string List(LearningFoundation foundations) =>
        string.Join(", ", Foundations.Where(f => foundations.HasFlag(f)).Select(Describe));

    /// <summary>
    /// A portfolio in one line (Milestone 3.1, task 3): "3 observations: Belonging 2, Well-being 0,
    /// Engagement 1, Expression 1. 1 shared with the family." An observation counts once for each
    /// foundation it shows.
    /// </summary>
    public static string Summary(IReadOnlyCollection<LearningFoundation> observations, int shared)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var counts = Foundations.Select(f => $"{Describe(f)} {observations.Count(o => o.HasFlag(f))}");
        return $"{observations.Count} observation{(observations.Count == 1 ? "" : "s")}: {string.Join(", ", counts)}. {shared} shared with the family.";
    }

    /// <summary>A portfolio's month heading: "December 2026".</summary>
    public static string Month(DateOnly day) => day.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What is wrong with an observation to log, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(DateOnly? observedOn, string? text, LearningFoundation foundations, DateOnly today)
    {
        var problems = new List<string>();
        if (observedOn is null)
        {
            problems.Add("Choose the day you saw it.");
        }
        else if (observedOn > today)
        {
            problems.Add("The day can't be in the future.");
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add("Write what you saw.");
        }
        else if (text.Trim().Length > MaxTextLength)
        {
            problems.Add($"What you saw can be at most {MaxTextLength} characters.");
        }
        if ((foundations & ~(LearningFoundation.Belonging | LearningFoundation.WellBeing | LearningFoundation.Engagement | LearningFoundation.Expression)) != 0
            || foundations == LearningFoundation.None)
        {
            problems.Add("Choose at least one foundation it shows.");
        }
        return problems;
    }
}
