using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Ratios;

/// <summary>A telephone number that goes with the emergency records.</summary>
public sealed record EmergencyNumber(string Name, string Number);

/// <summary>A parent or an emergency contact on a child's emergency record.</summary>
/// <param name="Relationship">As the centre typed it: "Mother", "Neighbour".</param>
/// <param name="MayNotPickUp">Must never be given the child, for example by court order.</param>
public sealed record EmergencyPerson(string Name, string Relationship, string? Phone, bool MayNotPickUp = false);

/// <summary>An allergy, medical condition or dietary need, and what staff do about it.</summary>
/// <param name="Kind">"Allergy", in the reader's language.</param>
public sealed record EmergencyHealthNote(string Kind, string Name, bool IsSevere, string? Instructions);

/// <summary>
/// One child's emergency information (Alberta plan, task 8), as the printed sheet and the classroom
/// tablet both show it.
/// </summary>
/// <param name="ChildName">First and last name as on the child's record, which a hospital asks for.</param>
/// <param name="GoesBy">The name the child answers to, when it isn't their first name.</param>
/// <param name="StartsOn">The child's first day when it is still to come, or null.</param>
/// <param name="Contacts">The emergency contacts who aren't parents: a parent is listed once, under <paramref name="Parents"/>.</param>
/// <param name="Immunization">What the centre noted from the child's latest immunization record, or null.</param>
/// <param name="NeverReleaseTo">Everyone who must never be given the child, whether or not they are listed above.</param>
public sealed record EmergencyRecord(
    Guid ChildId, string ChildName, string? GoesBy, DateOnly DateOfBirth, DateOnly? StartsOn,
    IReadOnlyList<EmergencyPerson> Parents, IReadOnlyList<EmergencyPerson> Contacts,
    IReadOnlyList<EmergencyHealthNote> Health, string? Immunization,
    IReadOnlyList<EmergencyPerson> NeverReleaseTo);

/// <summary>
/// The portable emergency records of an Alberta program. The Early Learning and Child Care
/// Regulation (Alta. Reg. 143/2008), Schedule 1, s. 24 has the licence holder keep a portable record
/// with each child's name and date of birth, a parent's name and telephone number, those of a person
/// to contact in an emergency, and the health information the parent gave, "including the child's
/// immunizations and allergies, if any" (s. 22(1)(a), (c), (d) and (g)), together with the telephone
/// numbers of the local emergency response service and the poison control centre. S. 4(2) has a staff
/// member take it along to an activity off the premises and in an emergency evacuation. The
/// province's Child Care Licensing Handbook (September 2025) says it can be "digital and/or paper
/// based" and must be easy to carry and at hand for staff. Read December 22, 2026; the regulation in
/// a copy current to September 30, 2025 (UNVERIFIED against the King's Printer's own text).
/// </summary>
public static class EmergencyRecordRules
{
    /// <summary>Whether a centre in the province keeps portable emergency records in Alaga: in Alberta.</summary>
    public static bool AppliesIn(string province) => province == Provinces.Alberta;

    /// <summary>The rule, as a page cites it.</summary>
    public const string Source = "Alta. Reg. 143/2008, Schedule 1, ss. 4(2) and 24";

    /// <summary>
    /// The numbers that go on every sheet. Alberta's are from MyHealth.Alberta.ca, "Emergency Phone
    /// Numbers" (read December 22, 2026): "Emergency Services (Ambulance, Fire, and Police)" and
    /// "Poison &amp; Drug Information Service (PADIS)", the province's poison control centre.
    /// </summary>
    public static IReadOnlyList<EmergencyNumber> Numbers(string province) => province == Provinces.Alberta
        ?
        [
            new(Words.Of("Ambulance, fire or police"), "911"),
            new(Words.Of("Poison control centre"), "1-800-332-1414"),
        ]
        : [];

    /// <summary>
    /// What a child's record lacks, or nothing. The regulation asks for a parent and, separately, for
    /// a person to contact in an emergency, so Alaga reads the second as somebody other than a parent:
    /// for an Alberta director to confirm. Health information is what the parent gave, "if any", so
    /// none on file isn't a gap.
    /// </summary>
    public static IReadOnlyList<string> Missing(EmergencyRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var missing = new List<string>();
        if (record.Parents.Count == 0)
        {
            missing.Add(Words.Of("a parent's name and phone number"));
        }
        else if (!record.Parents.Any(HasPhone))
        {
            missing.Add(Words.Of("a parent's phone number"));
        }
        if (record.Contacts.Count == 0)
        {
            missing.Add(Words.Of("an emergency contact who isn't a parent"));
        }
        else if (!record.Contacts.Any(HasPhone))
        {
            missing.Add(Words.Of("the emergency contact's phone number"));
        }
        return missing;
    }

    private static bool HasPhone(EmergencyPerson person) => !string.IsNullOrWhiteSpace(person.Phone);
}

/// <summary>The words of an emergency record, the same on the printed sheet and on the tablet.</summary>
public static class EmergencyRecordWords
{
    /// <summary>"Ana Santos (Mother)", or "Daniel Santos (Father), may not pick up", so whoever calls them knows.</summary>
    public static string Describe(EmergencyPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.MayNotPickUp ? Words.Of("{0}, may not pick up", Who(person)) : Who(person);
    }

    private static string Who(EmergencyPerson person) => $"{person.Name} ({person.Relationship})";

    /// <summary>The phone number, or that there is none.</summary>
    public static string Phone(EmergencyPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.Phone ?? Words.Of("No phone number on file");
    }

    /// <summary>"Allergy: Peanuts (severe)".</summary>
    public static string Describe(EmergencyHealthNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return note.IsSevere ? Words.Of("{0}: {1} (severe)", note.Kind, note.Name) : Words.Of("{0}: {1}", note.Kind, note.Name);
    }

    /// <summary>"Never release to Daniel Santos (Father)".</summary>
    public static string NeverRelease(EmergencyPerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return Words.Of("Never release to {0}", Who(person));
    }

    public static string Born(DateOnly day) => Words.Of("Born {0}", Dates.Format(day, "MMMM d, yyyy"));

    public static string Starts(DateOnly day) => Words.Of("Starts {0}", Dates.Format(day, "MMMM d, yyyy"));

    public static string GoesBy(string name) => Words.Of("Goes by {0}", name);

    public static string Immunization(string text) => Words.Of("Immunization: {0}", text);

    public static string NobodyOnFile => Words.Of("None on file");

    public static string NoHealthOnFile => Words.Of("No allergies or other health needs on file");

    /// <summary>"Ambulance, fire or police: 911".</summary>
    public static string Describe(EmergencyNumber number)
    {
        ArgumentNullException.ThrowIfNull(number);
        return Words.Of("{0}: {1}", number.Name, number.Number);
    }
}
