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

    /// <summary>The four foundations of Ontario's framework, in the document's order.</summary>
    public static readonly IReadOnlyList<LearningFoundation> OntarioFoundations =
        [LearningFoundation.Belonging, LearningFoundation.WellBeing, LearningFoundation.Engagement, LearningFoundation.Expression];

    /// <summary>
    /// The four holistic play-based goals of Alberta's framework, "Flight", in the document's order
    /// (s. 1.2, "Purpose"; flightframework.ca, read Dec 22, 2026).
    /// </summary>
    public static readonly IReadOnlyList<LearningFoundation> AlbertaGoals =
    [
        LearningFoundation.WellBeing, LearningFoundation.PlayAndPlayfulness,
        LearningFoundation.CommunicationAndLiteracies, LearningFoundation.DiversityAndSocialResponsibility,
    ];

    /// <summary>What a centre in the province tags its observations and planned activities with.</summary>
    public static IReadOnlyList<LearningFoundation> For(string province) => IsAlberta(province) ? AlbertaGoals : OntarioFoundations;

    /// <summary>
    /// Whether an observation needs at least one: Alaga's choice, not a rule. In Alberta it doesn't,
    /// as a program there chooses whether to use Flight at all ("you may wish to use Flight",
    /// Childcare licensing handbook, September 2025, Step 6).
    /// </summary>
    public static bool NeedsOne(string province) => !IsAlberta(province);

    /// <summary>
    /// Those an observation or activity is tagged with, in order, whichever province they are from:
    /// a child who moves to a centre in another province keeps the observations made before.
    /// </summary>
    public static IReadOnlyList<LearningFoundation> In(LearningFoundation tagged) =>
        OntarioFoundations.Union(AlbertaGoals).Where(f => tagged.HasFlag(f)).ToList();

    /// <summary>"Foundations it shows", or "Flight goals it shows", over the boxes to tick.</summary>
    public static string ShowsLabel(string province) =>
        IsAlberta(province) ? Words.Of("Flight goals it shows") : Words.Of("Foundations it shows");

    /// <summary>"Foundations it supports", or "Flight goals it supports", over a planned activity's boxes to tick.</summary>
    public static string SupportsLabel(string province) =>
        IsAlberta(province) ? Words.Of("Flight goals it supports") : Words.Of("Foundations it supports");

    /// <summary>"Foundation", or "Flight goal", over a list of them.</summary>
    public static string One(string province) => IsAlberta(province) ? Words.Of("Flight goal") : Words.Of("Foundation");

    /// <summary>What a family's page of observations says it is.</summary>
    public static string About(string childName, string province) => IsAlberta(province)
        ? Words.Of("What the centre's educators saw {0} do. Some may show goals of \"Flight: Alberta's Early Learning and Care Framework\": well-being, play and playfulness, communication and literacies, diversity and social responsibility.", childName)
        : Words.Of("What the centre's educators saw {0} do, and how it shows the four foundations of Ontario's \"How does learning happen?\": belonging, well-being, engagement and expression.", childName);

    private static bool IsAlberta(string province) => province == Provinces.Alberta;

    /// <summary>
    /// How each is written. In French, Ontario's as the Ministry's "Comment apprend-on? Pédagogie de
    /// l'Ontario pour la petite enfance" names them (ontario.ca/fr/page/comment-apprend-on-pedagogie-de-lontario-pour-la-petite-enfance,
    /// read Dec 6, 2026): appartenance, bien-être, engagement, expression. Alberta's as "Envol : Cadre pour
    /// les programmes d'apprentissage et de garde des jeunes enfants en Alberta" does (its overview
    /// chart on flightframework.ca, read Dec 22, 2026): bienêtre, jeu et esprit ludique, communication
    /// et littératies, diversité et responsabilité sociale.
    /// </summary>
    public static string Describe(LearningFoundation foundation) => foundation switch
    {
        LearningFoundation.Belonging => Words.Of("Belonging"),
        LearningFoundation.WellBeing => Words.Of("Well-being"),
        LearningFoundation.Engagement => Words.Of("Engagement"),
        LearningFoundation.Expression => Words.Of("Expression"),
        LearningFoundation.PlayAndPlayfulness => Words.Of("Play and playfulness"),
        LearningFoundation.CommunicationAndLiteracies => Words.Of("Communication and literacies"),
        LearningFoundation.DiversityAndSocialResponsibility => Words.Of("Diversity and social responsibility"),
        _ => throw new ArgumentOutOfRangeException(nameof(foundation), foundation, null),
    };

    /// <summary>The foundations or goals an observation shows, in order: "Belonging, Expression".</summary>
    public static string List(LearningFoundation foundations) => string.Join(", ", In(foundations).Select(Describe));

    /// <summary>
    /// A portfolio in one line (Milestone 3.1, task 3): "3 observations: Belonging 2, Well-being 0,
    /// Engagement 1, Expression 1. 1 shared with the family." An observation counts once for each
    /// foundation it shows. The province's own are always counted, and any other that an observation
    /// made elsewhere shows; where none is needed and none is shown, they are left out.
    /// </summary>
    public static string Summary(IReadOnlyCollection<LearningFoundation> observations, int shared, string province)
    {
        ArgumentNullException.ThrowIfNull(observations);
        var shown = observations.Aggregate(LearningFoundation.None, (all, o) => all | o);
        var number = observations.Count == 1 ? Words.Of("1 observation") : Words.Of("{0} observations", observations.Count);
        if (shown == LearningFoundation.None && !NeedsOne(province))
        {
            return Words.Of("{0}. {1} shared with the family.", number, shared);
        }
        var counts = For(province).Union(In(shown)).Select(f => $"{Describe(f)} {observations.Count(o => o.HasFlag(f))}");
        return Words.Of("{0}: {1}. {2} shared with the family.", number, string.Join(", ", counts), shared);
    }

    /// <summary>A portfolio's month heading: "December 2026".</summary>
    public static string Month(DateOnly day) => Dates.Format(day, "MMMM yyyy");

    /// <summary>What is wrong with an observation to log, in the form's order, or nothing.</summary>
    public static IReadOnlyList<string> Check(DateOnly? observedOn, string? text, LearningFoundation foundations, DateOnly today, string province)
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
        if (!AreFrom(foundations, province) || (foundations == LearningFoundation.None && NeedsOne(province)))
        {
            problems.Add(NeedsOne(province) ? Words.Of("Choose at least one foundation it shows.") : Words.Of("Choose goals from the list."));
        }
        return problems;
    }

    /// <summary>Whether each of these is one the province's centres are offered.</summary>
    public static bool AreFrom(LearningFoundation foundations, string province) =>
        (foundations & ~For(province).Aggregate((all, f) => all | f)) == LearningFoundation.None;
}
