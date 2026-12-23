using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared.Children;

namespace Alaga.Shared.Classroom;

/// <summary>A child on the tablet's list of allergies and food restrictions.</summary>
/// <param name="Badges">Severe ones first.</param>
public sealed record AllergyGroupChild(Guid Id, string Name, IReadOnlyList<HealthBadge> Badges);

/// <summary>
/// The children of one room who have an allergy or a food restriction (gaps in the plan, task 10). Ontario
/// asks for the list to be at hand in any area children may be, besides the kitchen and the rooms where it
/// is up (O. Reg. 137/15, s. 43(3)): the tablet has it, for the whole centre and without a connection.
/// </summary>
public sealed record AllergyGroup(string RoomName, IReadOnlyList<AllergyGroupChild> Children)
{
    /// <param name="firstRoomId">The room to start with: the one the tablet shows.</param>
    public static IReadOnlyList<AllergyGroup> Of(ClassroomDay day, Guid? firstRoomId = null)
    {
        ArgumentNullException.ThrowIfNull(day);
        var children = day.Children
            .Select(c => (Child: c, Badges: c.Badges.Where(b => !b.IsMedical).OrderByDescending(b => b.IsSevere).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase).ToList()))
            .Where(c => c.Badges.Count > 0)
            .ToLookup(c => day.Rooms.Any(r => r.Id == c.Child.RoomId) ? c.Child.RoomId : null, c => new AllergyGroupChild(c.Child.Id, c.Child.Name, c.Badges));
        var groups = day.Rooms
            .OrderByDescending(r => r.Id == firstRoomId)
            .Select(r => new AllergyGroup(r.Name, children[r.Id].ToList()))
            .Append(new AllergyGroup(Words.Of("No room yet"), children[null].ToList()));
        return groups.Where(g => g.Children.Count > 0).ToList();
    }

    /// <summary>"Allergy: Peanuts (severe)", as on the list that is up.</summary>
    public static string Describe(HealthBadge badge)
    {
        ArgumentNullException.ThrowIfNull(badge);
        return EmergencyRecordWords.Describe(new EmergencyHealthNote(badge.Kind, badge.Name, badge.IsSevere, Instructions: null));
    }
}
