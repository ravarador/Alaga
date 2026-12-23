using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Outings;

/// <summary>What the office's pages say about an outing (gaps in the plan, task 5).</summary>
public static class OutingText
{
    public static string Asked(OutingSent sent) => Words.Of("Asked {0}, with {1}.", Families(sent), Emails(sent));

    public static string Reminded(OutingSent sent) => Words.Of("Reminded {0}, with {1}.", Families(sent), Emails(sent));

    public static string Told(OutingSent sent) => Words.Of("Told {0}, with {1}.", Families(sent), Emails(sent));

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

    private static string Families(OutingSent sent) => sent.Children == 1 ? Words.Of("1 child's family") : Words.Of("{0} children's families", sent.Children);

    private static string Emails(OutingSent sent) => sent.Emails == 1 ? Words.Of("1 email") : Words.Of("{0} emails", sent.Emails);
}
