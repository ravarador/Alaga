namespace Alaga.Shared.Children;

/// <summary>One health alert as a badge: shown wherever the child appears, severe ones first and in red.</summary>
/// <param name="Kind">The kind in words.</param>
/// <param name="IsMedical">A medical condition, which isn't on the list of allergies and food restrictions (gaps in the plan, task 10); false in a copy a tablet made before that.</param>
public sealed record HealthBadge(string Name, bool IsSevere, string Kind, bool IsMedical = false);
