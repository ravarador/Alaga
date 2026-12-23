using System.Security.Cryptography;
using System.Text;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>What a child is allergic to, or a food they don't get.</summary>
/// <param name="IsRestriction">A food restriction, such as "No pork"; else an allergy.</param>
public sealed record ListedAllergy(string Name, bool IsSevere, bool IsRestriction = false);

/// <summary>A child on a centre's list of allergies and food restrictions.</summary>
/// <param name="StartsOn">Their first day, while it is still to come.</param>
public sealed record AllergyListChild(Guid ChildId, string Name, string? RoomName, DateOnly? StartsOn, IReadOnlyList<ListedAllergy> Items);

/// <summary>That somebody put a list up, or took the last one down when nobody was on it any more.</summary>
/// <param name="Children">How many children were on it.</param>
/// <param name="Fingerprint">What was on it, as <see cref="AllergyListRules.Fingerprint"/> has it.</param>
public sealed record AllergyListPosted(DateTimeOffset AtUtc, string ByName, int Children, string Fingerprint);

/// <summary>Whether the list on the wall is the list as it is now.</summary>
public enum AllergyListStanding
{
    /// <summary>No child has an allergy or a food restriction on file, and no list is up.</summary>
    NothingToPutUp,

    /// <summary>There is a list, and nobody has said yet that it is up.</summary>
    NotUp,

    UpToDate,

    /// <summary>The list has changed since it was put up.</summary>
    Changed,

    /// <summary>A list is up, and no child would be on it now.</summary>
    ToTakeDown,
}

/// <summary>
/// The list of allergies and food restrictions a centre puts up (gaps in the plan, task 10).
/// <para>
/// Ontario (O. Reg. 137/15, s. 43(3), read on ontario.ca on December 23, 2026): a centre posts a list of the
/// children who have allergies or food restrictions, with what each is allergic to or may not have, in each
/// cooking and serving area and in each play area or play room, and keeps it available and accessible in any
/// other area where children may be. The ministry's licensing manual, part 6, adds that each copy names
/// every such child of the centre, because children change rooms, and that it is kept up to date and matches
/// each child's individualized plan.
/// </para>
/// <para>
/// Alberta: neither the licensing handbook (September 2025) nor the parts of Alta. Reg. 143/2008 that Alaga
/// goes by say anything of such a list (read December 22 and 23, 2026). So a centre there can print it, and
/// Alaga doesn't count a missing one.
/// </para>
/// </summary>
public static class AllergyListRules
{
    /// <summary>
    /// How long before a child's first day they are on the list, so that it is up when they come. The
    /// regulation says nothing about it: this is the app's own, to keep the health of a child who
    /// comes months from now off the wall.
    /// </summary>
    public const int DaysBeforeStart = 7;

    /// <summary>Whether the province asks a centre to put the list up.</summary>
    public static bool IsRequired(string province) => province == Provinces.Ontario;

    /// <summary>Whether a child is on the list on a day, by their first day at the centre.</summary>
    public static bool IsListed(DateOnly? startDate, DateOnly today) => startDate is not { } first || first <= today.AddDays(DaysBeforeStart);

    /// <summary>
    /// What a list says, as a short code: two lists with the same one say the same. It lets the app tell that
    /// a list on the wall is out of date without keeping a second copy of the children's health.
    /// </summary>
    /// <remarks>A first day to come isn't in it, since the list needn't be replaced when that day is there.</remarks>
    public static string Fingerprint(IEnumerable<AllergyListChild> children)
    {
        ArgumentNullException.ThrowIfNull(children);
        var text = new StringBuilder();
        // Lengths go before each text, so that no two different lists read the same.
        void Add(string? part) => text.Append(part?.Length ?? -1).Append(':').Append(part).Append('\n');
        foreach (var child in children.OrderBy(c => c.ChildId))
        {
            Add(child.ChildId.ToString("N"));
            Add(child.Name);
            Add(child.RoomName);
            foreach (var item in child.Items.OrderBy(i => i.IsRestriction).ThenBy(i => i.Name, StringComparer.Ordinal).ThenBy(i => i.IsSevere))
            {
                Add(item.IsRestriction ? "restriction" : "allergy");
                Add(item.Name);
                Add(item.IsSevere ? "severe" : "");
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <param name="last">The last time somebody said that the list is up, or that they took it down.</param>
    public static AllergyListStanding Standing(int children, string fingerprint, AllergyListPosted? last) => (children, last) switch
    {
        (0, null or { Children: 0 }) => AllergyListStanding.NothingToPutUp,
        (0, _) => AllergyListStanding.ToTakeDown,
        (_, null or { Children: 0 }) => AllergyListStanding.NotUp,
        _ => last.Fingerprint == fingerprint ? AllergyListStanding.UpToDate : AllergyListStanding.Changed,
    };

    /// <summary>Whether somebody still has to put the list up, replace it or take it down.</summary>
    public static bool IsToDo(AllergyListStanding standing) =>
        standing is AllergyListStanding.NotUp or AllergyListStanding.Changed or AllergyListStanding.ToTakeDown;
}

/// <summary>The words about the list, the same on the page, on paper and in Inspection.</summary>
public static class AllergyListWords
{
    /// <summary>"Allergy: Peanuts (severe)", "Dietary need: No pork": as on a child's page and the emergency records.</summary>
    public static string Describe(ListedAllergy item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return EmergencyRecordWords.Describe(new EmergencyHealthNote(
            item.IsRestriction ? Words.Of("Dietary need") : Words.Of("Allergy"), item.Name, item.IsSevere, Instructions: null));
    }

    /// <summary>"Starts January 4".</summary>
    public static string? Starts(AllergyListChild child)
    {
        ArgumentNullException.ThrowIfNull(child);
        return child.StartsOn is { } day ? EmergencyRecordWords.Starts(day) : null;
    }

    /// <param name="at">When it was put up, in the centre's time.</param>
    public static string Standing(AllergyListStanding standing, DateTimeOffset? at, string? byName)
    {
        var day = at is { } when ? Dates.Format(when, "MMMM d, yyyy") : "";
        return standing switch
        {
            AllergyListStanding.NothingToPutUp => Words.Of("No child has an allergy or a food restriction on file, so there is no list to put up."),
            AllergyListStanding.NotUp => Words.Of("Nobody has said yet that the list is up."),
            AllergyListStanding.UpToDate => Words.Of("{0} put it up on {1}. Nothing on it has changed since.", byName, day),
            AllergyListStanding.Changed => Words.Of("The list has changed since {0} put it up on {1}. Print it again and replace every copy.", byName, day),
            AllergyListStanding.ToTakeDown => Words.Of("No child has an allergy or a food restriction on file any more. Take down every copy of the list from {0}.", day),
            _ => "",
        };
    }
}
