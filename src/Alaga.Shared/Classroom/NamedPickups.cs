using Alaga.Ratios;

namespace Alaga.Shared.Classroom;

/// <summary>A child's pickup list on a day, with whom a parent named for that day only (gaps in the plan, task 2).</summary>
public static class NamedPickups
{
    /// <summary>
    /// The list with the people named for the day first. Someone who may never pick the child up isn't
    /// added, whatever a parent wrote; nor is someone on the list already. A contact who isn't on the
    /// pickup list, and is named for the day, shows once.
    /// </summary>
    public static IReadOnlyList<PickupPerson> With(IReadOnlyList<PickupPerson> list, DayNotices today)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(today);
        var named = today.Pickups.Where(n => n.Person is { } person && !list.Any(p => p.Status switch
        {
            PickupStatus.MayNotPickUp => AttendanceNoticeRules.IsSamePerson(person, p.Name, p.Phone),
            PickupStatus.MayPickUp => AttendanceNoticeRules.IsSamePerson(person, p.Name, null),
            _ => false,
        })).ToList();
        return named.Count == 0
            ? list
            : [
                .. named.Select(n => new PickupPerson(n.Id, n.Person!.Name, n.Person.Relationship, PickupStatus.MayPickUp, Phone: n.Person.Phone, NamedBy: n.ToldBy)),
                .. list.Where(p => p.Status != PickupStatus.NotOnPickupList || !named.Any(n => AttendanceNoticeRules.IsSamePerson(n.Person!, p.Name, null))),
            ];
    }
}
