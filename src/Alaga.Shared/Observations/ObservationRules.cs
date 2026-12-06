using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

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

    /// <summary>
    /// How a foundation is written. In French, as the Ministry's "Comment apprend-on? Pédagogie de
    /// l'Ontario pour la petite enfance" names them (ontario.ca/fr/page/comment-apprend-on-pedagogie-de-lontario-pour-la-petite-enfance,
    /// read Dec 6, 2026): appartenance, bien-être, engagement, expression.
    /// </summary>
    public static string Describe(LearningFoundation foundation) => foundation switch
    {
        LearningFoundation.Belonging => Words.Of("Belonging"),
        LearningFoundation.WellBeing => Words.Of("Well-being"),
        LearningFoundation.Engagement => Words.Of("Engagement"),
        LearningFoundation.Expression => Words.Of("Expression"),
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
    public static string Month(DateOnly day) => Dates.Format(day, "MMMM yyyy");

    /// <summary>What is wrong with an observation to log, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(DateOnly? observedOn, string? text, LearningFoundation foundations, DateOnly today)
    {
        var problems = new List<string>();
        if (observedOn is null)
        {
            problems.Add(Words.Of("Choose the day you saw it."));
        }
        else if (observedOn > today)
        {
            problems.Add(Words.Of("The day can't be in the future."));
        }
        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add(Words.Of("Write what you saw."));
        }
        else if (text.Trim().Length > MaxTextLength)
        {
            problems.Add(Words.Of("What you saw can be at most {0} characters.", MaxTextLength));
        }
        if ((foundations & ~(LearningFoundation.Belonging | LearningFoundation.WellBeing | LearningFoundation.Engagement | LearningFoundation.Expression)) != 0
            || foundations == LearningFoundation.None)
        {
            problems.Add(Words.Of("Choose at least one foundation it shows."));
        }
        return problems;
    }
}
