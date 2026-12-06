using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Data.Rules;

/// <summary>
/// Checks a room's setup against its age group's ratio rule. Problems are warnings, not errors:
/// the room still saves, and the director decides.
/// </summary>
public static class RoomCheck
{
    public static IReadOnlyList<string> Warnings(int licensedCapacity, RatioRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var warnings = new List<string>();

        if (licensedCapacity > rule.MaxGroupSize)
        {
            warnings.Add(
                Words.Of("The capacity of {0} is more than the maximum group of {1} for {2} rooms.",
                    licensedCapacity, rule.MaxGroupSize, AgeGroupNames.Describe(rule.AgeGroup)));
        }

        return warnings;
    }
}
