using Alaga.Ratios.Localization;

namespace Alaga.Data.Entities;

/// <summary>
/// Canada's provinces and territories, by their two-letter codes. A centre's province picks its
/// rules; Alaga has rules for a province once it has a rule pack. It lives in the ratio guard's
/// library, as <see cref="AgeGroup"/> does, so the tablet and the guard can name a centre's
/// province too, and keeps its original namespace.
/// </summary>
public static class Provinces
{
    public const string Alberta = "AB";
    public const string BritishColumbia = "BC";
    public const string Manitoba = "MB";
    public const string NewBrunswick = "NB";
    public const string NewfoundlandAndLabrador = "NL";
    public const string NorthwestTerritories = "NT";
    public const string NovaScotia = "NS";
    public const string Nunavut = "NU";
    public const string Ontario = "ON";
    public const string PrinceEdwardIsland = "PE";
    public const string Quebec = "QC";
    public const string Saskatchewan = "SK";
    public const string Yukon = "YT";

    /// <summary>All 13, in the order of their English names.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Alberta, BritishColumbia, Manitoba, NewBrunswick, NewfoundlandAndLabrador, NorthwestTerritories, NovaScotia,
        Nunavut, Ontario, PrinceEdwardIsland, Quebec, Saskatchewan, Yukon,
    ];

    /// <summary>
    /// The name in the language shown now: "British Columbia", "Colombie-Britannique". A code that
    /// isn't one of the 13 shows as it is.
    /// </summary>
    public static string Name(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return code.Trim() switch
        {
            Alberta => Words.Of("Alberta"),
            BritishColumbia => Words.Of("British Columbia"),
            Manitoba => Words.Of("Manitoba"),
            NewBrunswick => Words.Of("New Brunswick"),
            NewfoundlandAndLabrador => Words.Of("Newfoundland and Labrador"),
            NorthwestTerritories => Words.Of("Northwest Territories"),
            NovaScotia => Words.Of("Nova Scotia"),
            Nunavut => Words.Of("Nunavut"),
            Ontario => Words.Of("Ontario"),
            PrinceEdwardIsland => Words.Of("Prince Edward Island"),
            Quebec => Words.Of("Quebec"),
            Saskatchewan => Words.Of("Saskatchewan"),
            Yukon => Words.Of("Yukon"),
            var other => other,
        };
    }
}
