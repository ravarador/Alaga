namespace Alaga.Data.Entities;

/// <summary>
/// One version of a province's childcare rules, in force from <see cref="EffectiveFrom"/> until
/// <see cref="EffectiveTo"/> (open-ended when null). The rules are data, not code, because they
/// change: a new version is a new pack, and the old one stays for the dates it covered.
/// Milestone 0.3 holds ratios and group sizes; fee caps and deadlines join it later.
/// </summary>
public class RulePack
{
    public Guid Id { get; set; }

    /// <summary>The two-letter province code, for example "ON".</summary>
    public required string Province { get; set; }

    public required string Name { get; set; }

    /// <summary>The first day the pack applies.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>The last day the pack applies, or null while it is current.</summary>
    public DateOnly? EffectiveTo { get; set; }

    /// <summary>Where the rules come from, so a director can check them.</summary>
    public required string Source { get; set; }

    public List<RatioRule> RatioRules { get; } = [];
}
