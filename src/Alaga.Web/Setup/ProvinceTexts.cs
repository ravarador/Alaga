using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Setup;

/// <summary>
/// What the setup pages say about a province's rules (Alberta plan, task 5). A sentence that rests on
/// Ontario's rules is for Ontario's centres. Elsewhere the page says what the field does and names no
/// rule, unless Alaga has read that province's.
/// </summary>
public static class ProvinceTexts
{
    /// <summary>What the first centre's form is for. Only Ontario's ratios follow the opening hours (O. Reg. 137/15, s. 8(4)).</summary>
    /// <param name="province">The province chosen, or empty when none is yet.</param>
    public static string FirstCentre(string province) => province == Provinces.Ontario
        ? Words.Of("Its name, time zone and opening hours. Reduced ratios at arrival and departure follow the hours.")
        : Words.Of("Its name, province, time zone and opening hours.");

    public static string OpeningHours(string province) => province == Provinces.Ontario
        ? Words.Of("The same hours every day the centre is open. Reduced ratios at arrival and departure follow them.")
        : Words.Of("The same hours every day the centre is open.");

    /// <summary>
    /// The province's rule on checking sleeping children, or null when Alaga knows of none. Ontario:
    /// O. Reg. 137/15, s. 33.1(2)(a) and (c)(vi), read on e-Laws on Dec 5, 2026: staff periodically
    /// check each sleeping child in a licensed infant or toddler age group, as often as the centre's
    /// written sleep policy says. Alberta's Child Care Licensing Handbook (September 2025) has none.
    /// </summary>
    public static string? SleepChecks(string province) => province == Provinces.Ontario
        ? Words.Of("Ontario requires checks of each sleeping child in infant and toddler groups, as often as your sleep policy says (O. Reg. 137/15, s. 33.1).")
        : null;

    /// <summary>
    /// The documents pages name what a centre publishes. Ontario's have a program statement beside
    /// the parent handbook (O. Reg. 137/15, s. 45 and 46).
    /// </summary>
    public static string NoDocuments(string province, string centreName) => province == Provinces.Ontario
        ? Words.Of("{0} hasn't published a parent handbook or program statement yet.", centreName)
        : Words.Of("{0} hasn't published any documents yet.", centreName);

    public static string ChangedDocument(string province) => province == Provinces.Ontario
        ? Words.Of("Publishing a changed handbook or program statement makes a new version, and families sign again.")
        : Words.Of("Publishing a changed document makes a new version, and families sign again.");

    /// <param name="provinces">The provinces of the centres the family's children go to.</param>
    public static string NoFamilyDocuments(IEnumerable<string> provinces) => provinces.Contains(Provinces.Ontario)
        ? Words.Of("The centre hasn't published a parent handbook or program statement here yet.")
        : Words.Of("The centre hasn't published any documents here yet.");

    /// <summary>What is behind the "Documents" link on the family's page.</summary>
    /// <param name="provinces">The provinces of the centres the family's children go to.</param>
    public static string FamilyDocuments(IEnumerable<string> provinces) => provinces.Contains(Provinces.Ontario)
        ? Words.Of("the parent handbook and program statement to read and sign.")
        : Words.Of("what the centre asks you to read and sign.");

    /// <summary>What a room's sleep checks do on the classroom tablet, with the province's rule when there is one.</summary>
    public static string RoomSleepChecks(string province) => province == Provinces.Ontario
        ? Words.Of("While a child in this room naps, the classroom tablet asks for a check when one is due, and shows a late one. Ontario requires checks of each sleeping child in infant and toddler groups, as often as your sleep policy says (O. Reg. 137/15, s. 33.1).")
        : Words.Of("While a child in this room naps, the classroom tablet asks for a check when one is due, and shows a late one.");
}
