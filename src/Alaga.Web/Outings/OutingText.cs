using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Outings;

/// <summary>What the office's pages say about an outing (gaps in the plan, task 5).</summary>
public static class OutingText
{
    public static string Asked(OutingSent sent) => Words.Of("Asked {0}, with {1}.", Families(sent.Children), Emails(sent.Emails));

    public static string Reminded(OutingSent sent) => Words.Of("Reminded {0}, with {1}.", Families(sent.Children), Emails(sent.Emails));

    public static string Told(OutingSent sent) => Told(sent.Children, sent.Emails);

    /// <summary>"Told 12 children's families, with 15 emails.", for the calendar too.</summary>
    public static string Told(int children, int emails) => Words.Of("Told {0}, with {1}.", Families(children), Emails(emails));

    /// <summary>The emails that didn't go out, or null.</summary>
    public static string? Problems(OutingSent? sent) => sent is { Problems.Count: > 0 } ? string.Join(" ", sent.Problems) : null;

    /// <summary>How an outing came to its end before its day, or null.</summary>
    public static string? Ended(OutingView outing)
    {
        ArgumentNullException.ThrowIfNull(outing);
        if (outing.EndedAt is not { } at)
        {
            return null;
        }
        var on = Dates.Format(at, "MMMM d, yyyy 'at' h:mm tt");
        return outing.ReplacedById is not null ? Words.Of("Changed by {0} on {1}, so these answers no longer count.", outing.EndedBy, on)
            : outing.Plan.Kind == OutingKind.OneDay ? Words.Of("Called off by {0} on {1}.", outing.EndedBy, on)
            : Words.Of("Ended by {0} on {1}.", outing.EndedBy, on);
    }

    private static string Families(int children) => children == 1 ? Words.Of("1 child's family") : Words.Of("{0} children's families", children);

    private static string Emails(int emails) => emails == 1 ? Words.Of("1 email") : Words.Of("{0} emails", emails);
}
