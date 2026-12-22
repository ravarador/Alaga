using Alaga.Ratios;
using Alaga.Ratios.Localization;

namespace Alaga.Shared.Classroom;

/// <summary>Some of the emergency records on the tablet, under one heading (Alberta plan, task 8).</summary>
public sealed record EmergencyGroup(string Title, IReadOnlyList<EmergencyRecord> Records)
{
    /// <summary>
    /// A room's records today: the children in it now, whatever their own room is, then the rest of
    /// the room's own children, who may be on their way or in another room.
    /// </summary>
    public static IReadOnlyList<EmergencyGroup> Of(ClassroomState state, ClassroomRoom room)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(room);
        var records = ById(state.Day);
        var children = state.ChildrenFor(room.Id).Where(r => records.ContainsKey(r.Child.Id))
            .ToLookup(r => r.IsPresent && r.Presence!.RoomId == room.Id, r => records[r.Child.Id]);
        var here = children[true].ToList();
        var others = children[false].ToList();
        List<EmergencyGroup> groups = [new(Words.Of("In the room now ({0})", here.Count), here)];
        if (others.Count > 0)
        {
            groups.Add(new(Words.Of("Not in the room now ({0})", others.Count), others));
        }
        return groups;
    }

    /// <summary>
    /// Every room's records from a day kept on the device, for when today's can't be loaded: who is
    /// here isn't known then, so each room lists all its children.
    /// </summary>
    public static IReadOnlyList<EmergencyGroup> Of(ClassroomDay kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var records = ById(kept);
        var children = kept.Children.Where(c => records.ContainsKey(c.Id)).ToLookup(c => c.RoomId, c => records[c.Id]);
        return kept.Rooms.Select(r => (r.Name, Records: children[r.Id].ToList()))
            .Append((Name: Words.Of("No room yet"), Records: children[null].ToList()))
            .Where(g => g.Records.Count > 0)
            .Select(g => new EmergencyGroup(Words.Of("{0} ({1})", g.Name, g.Records.Count), g.Records))
            .ToList();
    }

    private static Dictionary<Guid, EmergencyRecord> ById(ClassroomDay day) => (day.EmergencyRecords ?? []).ToDictionary(r => r.ChildId);
}
