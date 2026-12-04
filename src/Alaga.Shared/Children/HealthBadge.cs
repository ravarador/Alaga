namespace Alaga.Shared.Children;

/// <summary>One health alert as a badge: shown wherever the child appears, severe ones first and in red.</summary>
public sealed record HealthBadge(string Name, bool IsSevere, string Kind);
