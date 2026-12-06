using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>What the centre holds about a child's immunization (Milestone 2.6, task 3).</summary>
public enum ImmunizationStatus
{
    /// <summary>The child's immunization record, received from the family.</summary>
    Record,

    /// <summary>A Statement of Medical Exemption, filled in by a health care practitioner (O. Reg. 137/15, s. 35(2)(b)).</summary>
    MedicalExemption,

    /// <summary>A Statement of Conscience or Religious Belief from a parent (s. 35(2)(a)).</summary>
    ConscienceExemption,

    /// <summary>The child attends school, so s. 35(1) doesn't apply.</summary>
    AttendsSchool,
}

/// <summary>
/// The centre's note of a child's immunization record or exemption (Milestone 2.6, task 3): what
/// was received and on which day, and, for a record, the day an updated one is due. O. Reg. 137/15,
/// s. 35(1) has the licensee ensure a child not attending school is immunized as the local medical
/// officer of health directs, before admission and from time to time after; s. 35(2) and (3) allow a
/// parent's objection of religion or conscience, or a practitioner's medical reasons, on a form the
/// Minister approves (checked on e-Laws, Dec 6, 2026). Rows are never changed or deleted: a new
/// record is a new row, and the latest one stands.
/// </summary>
public class ImmunizationRecord : ITenantOwned
{
    public const int MaxNoteLength = 500;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    public ImmunizationStatus Status { get; set; }

    /// <summary>The day the centre received the record or the form, local to the centre.</summary>
    public DateOnly ReceivedOn { get; set; }

    /// <summary>For a record: the day an updated record is due (the child's next vaccines), or null when none is due before school.</summary>
    public DateOnly? NextDueOn { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public string RecordedByName { get; set; } = "";
}
