using Alaga.Data.Entities;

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
                $"The capacity of {licensedCapacity} is more than the maximum group of {rule.MaxGroupSize} " +
                $"for {AgeGroupNames.Describe(rule.AgeGroup)} rooms.");
        }

        return warnings;
    }
}
