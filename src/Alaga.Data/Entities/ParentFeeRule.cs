namespace Alaga.Data.Entities;

/// <summary>
/// What a province lets a centre with its grant charge parents, from <see cref="EffectiveFrom"/> until
/// <see cref="EffectiveTo"/>. Data, like a <see cref="RulePack"/>, because the amounts change with each
/// agreement: new ones are a new row, and the old row stays for the months it covered. Its dates are the
/// agreement's, not those of the province's ratios, so it is a table of its own.
/// </summary>
public class ParentFeeRule
{
    public Guid Id { get; set; }

    /// <summary>The two-letter province code, for example "AB".</summary>
    public required string Province { get; set; }

    /// <summary>The first day the amounts apply, the first of a month.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>The last day the province has set them for, or null when it named none.</summary>
    public DateOnly? EffectiveTo { get; set; }

    /// <summary>The most a month for a child registered for 100 hours or more.</summary>
    public decimal FullTimeLimit { get; set; }

    /// <summary>The most a month for a child registered for 50 to 99 hours.</summary>
    public decimal PartTimeLimit { get; set; }

    /// <summary>What the grant takes off a preschool fee each month, or the whole fee where that is less.</summary>
    public decimal PreschoolReduction { get; set; }

    /// <summary>Where the amounts come from, so a director can check them.</summary>
    public required string Source { get; set; }
}
