using Alaga.Data.Entities;
using Alaga.Ratios;

namespace Alaga.Data.Rules;

/// <summary>Turns a rule pack from the database into the ratio guard's rules for the day it covers.</summary>
public static class GuardRuleBook
{
    public static GuardRule ToGuardRule(RatioRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return new GuardRule(
            rule.AgeGroup, rule.MinAgeMonths, rule.MaxAgeMonths,
            rule.Staff, rule.Children, rule.MaxGroupSize,
            rule.QualifiedStaff, rule.QualifiedStaffOf,
            rule.ReducedStaff, rule.ReducedChildren, rule.MixedAgePercent);
    }

    /// <summary>The guard's rules from a pack and its ratio rules.</summary>
    public static GuardRules ToGuardRules(RulePack pack, IEnumerable<RatioRule> ratioRules)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(ratioRules);
        FamilyGroupRule? family = pack is
        {
            FamilyMaxChildren: { } max, FamilyMaxUnder24Months: { } maxUnder24,
            FamilyOneStaffMaxChildren: { } oneMax, FamilyOneStaffMaxUnder24Months: { } oneUnder24,
            FamilyThreeStaffAboveChildren: { } threeAbove, FamilyThreeStaffUnderMonths: { } threeUnder,
        }
            ? new FamilyGroupRule(max, maxUnder24, oneMax, oneUnder24, threeAbove, threeUnder)
            : null;
        return new GuardRules(
            ratioRules.Select(ToGuardRule).ToList(), pack.TwoAdultsFromChildren, pack.TwoAdultsFromInfants, family);
    }
}
