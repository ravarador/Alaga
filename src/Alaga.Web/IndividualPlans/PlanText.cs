using Alaga.Ratios.Localization;

namespace Alaga.Web.IndividualPlans;

/// <summary>What the office's pages say about a child's plan (gaps in the plan, task 6).</summary>
public static class PlanText
{
    public static string Asked(PlanSent sent) => sent.Emails switch
    {
        0 => Words.Of("Saved. No email went out, so ask the parent to read it and agree."),
        1 => Words.Of("Saved. The family is asked to read it, with 1 email."),
        var emails => Words.Of("Saved. The family is asked to read it, with {0} emails.", emails),
    };

    public static string Reminded(PlanSent sent) => sent.Emails == 1
        ? Words.Of("The family is reminded, with 1 email.")
        : Words.Of("The family is reminded, with {0} emails.", sent.Emails);

    public static string Ended(PlanSent sent) => sent.Emails switch
    {
        0 => Words.Of("The plan has ended. No email went out, so tell the family."),
        1 => Words.Of("The plan has ended. The family is told, with 1 email."),
        var emails => Words.Of("The plan has ended. The family is told, with {0} emails.", emails),
    };

    /// <summary>The emails that didn't go out, or null.</summary>
    public static string? Problems(PlanSent? sent) => sent is { Problems.Count: > 0 } ? string.Join(" ", sent.Problems) : null;

    /// <summary>When a plan held, and how it ended: "From January 4 to March 2, 2027, then changed by Dana Director".</summary>
    public static string Period(PlanView plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var from = Dates.Format(plan.WrittenAt, "MMMM d, yyyy");
        if (plan.EndedAt is not { } ended)
        {
            return Words.Of("Since {0}", from);
        }
        var to = Dates.Format(ended, "MMMM d, yyyy");
        return plan.IsReplaced
            ? Words.Of("From {0} to {1}, then changed by {2}", from, to, plan.EndedBy)
            : Words.Of("From {0} to {1}, then ended by {2}", from, to, plan.EndedBy);
    }

    /// <summary>In one line, where a child's plan stands: for the child's page.</summary>
    public static string InShort(PlanView plan, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var lines = new List<string> { Alaga.Ratios.IndividualPlanWords.Standing(plan.Agreed, today) };
        lines.Add(plan.Unread.Count switch
        {
            0 => Words.Of("Everyone who works here has read it."),
            1 => Words.Of("1 person who works here hasn't read it yet."),
            var unread => Words.Of("{0} people who work here haven't read it yet.", unread),
        });
        if (plan.MedicationExpiresOn is { } day && Alaga.Ratios.IndividualPlanRules.IsExpiring(day, today))
        {
            lines.Add(Alaga.Ratios.IndividualPlanWords.ExpiryText(day, today));
        }
        return string.Join(" ", lines);
    }
}
