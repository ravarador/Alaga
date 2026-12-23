using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Classroom;

namespace Alaga.Web.IndividualPlans;

/// <summary>Whether a child should have an individualized plan, as far as their health alerts tell.</summary>
public enum PlanNeed
{
    None,

    /// <summary>A medical condition that nobody marked severe. Only the director and the parent know whether staff need a plan for it.</summary>
    Perhaps,

    /// <summary>An alert marked severe: something that can put the child's life at risk.</summary>
    Yes,
}

/// <summary>What is missing about one child's plan.</summary>
/// <param name="Problems">Each as a sentence.</param>
public sealed record PlanGap(Guid ChildId, string ChildName, string? RoomName, IReadOnlyList<string> Problems);

/// <summary>
/// Who should have an individualized plan, and what is missing about it (gaps in the plan, task 6). It is
/// read from the health alerts a centre keeps, so it is Alaga's reading of the rules in
/// <see cref="IndividualPlanRules"/>: a severe alert calls for a plan, another medical condition may, and
/// a mild allergy or a dietary need doesn't.
/// </summary>
public static class PlanNeeds
{
    /// <summary>Up to this many names stand in a line of what is missing; more are counted.</summary>
    public const int MaxNames = 5;

    public static PlanNeed Of(IEnumerable<HealthAlert> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var need = PlanNeed.None;
        foreach (var alert in alerts)
        {
            if (alert.IsSevere)
            {
                return PlanNeed.Yes;
            }
            if (alert.Kind == HealthAlertKind.MedicalCondition)
            {
                need = PlanNeed.Perhaps;
            }
        }
        return need;
    }

    /// <summary>
    /// What a child's first plan starts with: what the alerts already say the child has and what staff do,
    /// for the director to complete with the parent.
    /// </summary>
    public static IndividualPlanContent StartWith(IEnumerable<HealthAlert> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var about = InOrder(alerts.Where(a => a.IsSevere || a.Kind == HealthAlertKind.MedicalCondition));
        return IndividualPlanRules.Tidy(new IndividualPlanContent(
            SevereAllergy: about.Any(a => a.Kind == HealthAlertKind.Allergy),
            MedicalNeed: about.Any(a => a.Kind != HealthAlertKind.Allergy),
            Condition: string.Join("; ", about.Select(a => a.Kind == HealthAlertKind.Allergy ? Words.Of("Allergy: {0}", a.Name) : a.Name)),
            Signs: "",
            Steps: string.Join('\n', about.Select(a => a.Instructions).Where(i => !string.IsNullOrWhiteSpace(i)))));
    }

    /// <summary>What to say about a child without a plan: nothing, unless a severe alert calls for one.</summary>
    public static IReadOnlyList<string> NoPlan(IEnumerable<HealthAlert> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var severe = InOrder(alerts.Where(a => a.IsSevere));
        return severe.Count == 0 ? [] : [Words.Of("No plan, with a severe alert: {0}.", string.Join(", ", severe.Select(a => a.Name)))];
    }

    /// <summary>What is missing about the plan a child has.</summary>
    /// <param name="unread">The staff who haven't read it, by name.</param>
    public static IReadOnlyList<string> Problems(ClassroomPlan plan, IReadOnlyList<string> unread, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(unread);
        var problems = new List<string>();
        if (!IndividualPlanRules.IsAgreed(plan.Agreed, today))
        {
            problems.Add(IndividualPlanWords.Standing(plan.Agreed, today));
        }
        if (unread.Count > 0)
        {
            problems.Add(unread.Count > MaxNames
                ? Words.Of("Not read yet by {0} people who work here.", unread.Count)
                : Words.Of("Not read yet by {0}.", string.Join(", ", unread)));
        }
        if (plan.MedicationExpiresOn is { } day && IndividualPlanRules.IsExpired(day, today))
        {
            problems.Add(IndividualPlanWords.ExpiryText(day, today));
        }
        return problems;
    }

    private static List<HealthAlert> InOrder(IEnumerable<HealthAlert> alerts) =>
        alerts.OrderByDescending(a => a.IsSevere).ThenBy(a => a.Kind).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
}
