using Alaga.Data.Entities;

namespace Alaga.Web.Setup;

/// <summary>
/// The provinces this site lets an owner open a centre in (Alberta plan, task 2), from the setting
/// <see cref="Setting"/>: two-letter codes separated by commas. Without it, every province whose
/// rules are finished: Ontario, and Alberta since task 6. The setting can offer fewer, or a
/// province still being built, to try it. A province also needs a rule pack in force: see
/// <see cref="SetupService.ProvincesAsync"/>.
/// </summary>
public sealed class OfferedProvinces
{
    public const string Setting = "Provinces:Offered";

    /// <summary>What a site offers when the setting is empty.</summary>
    public static OfferedProvinces Default { get; } = new([Provinces.Alberta, Provinces.Ontario]);

    private OfferedProvinces(IReadOnlyList<string> codes) => Codes = codes;

    /// <summary>The provinces' codes, in the order of their names.</summary>
    public IReadOnlyList<string> Codes { get; }

    /// <summary>
    /// Reads the setting, "ON, AB". A code that isn't a province or territory stops the website from
    /// starting, as other settings that can't work do: skipping it would hide the mistake.
    /// </summary>
    public static OfferedProvinces From(string? setting)
    {
        var codes = (setting ?? "")
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(c => c.ToUpperInvariant())
            .ToHashSet();
        if (codes.FirstOrDefault(c => !Provinces.All.Contains(c)) is { } unknown)
        {
            throw new InvalidOperationException(
                $"The setting {Setting} has \"{unknown}\", which isn't a province or territory. Use two-letter codes separated by commas, such as \"ON, AB\".");
        }
        return codes.Count == 0 ? Default : new([.. Provinces.All.Where(codes.Contains)]);
    }
}
