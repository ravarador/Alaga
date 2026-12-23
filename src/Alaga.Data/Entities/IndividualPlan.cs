using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// A child's individualized plan, for a severe allergy or another medical need (gaps in the plan, task
/// 6). A parent agrees to what it says and staff read it, so that never changes: a director who changes
/// it ends it and puts another in its place, which is agreed to and read again. A trigger enforces that.
/// A child has one plan at a time, which does for everything they have.
/// </summary>
public class IndividualPlan : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    public Child Child { get; set; } = null!;

    /// <summary>For an allergy that can cause anaphylaxis.</summary>
    public bool SevereAllergy { get; set; }

    /// <summary>For another medical need, such as asthma, diabetes or epilepsy.</summary>
    public bool MedicalNeed { get; set; }

    /// <summary>What the child has: "Anaphylactic allergy to peanuts".</summary>
    public required string Condition { get; set; }

    /// <summary>What staff see when it happens.</summary>
    public required string Signs { get; set; }

    /// <summary>What staff do then.</summary>
    public required string Steps { get; set; }

    /// <summary>The medication for it: which, how much, when to give it, and where it is kept.</summary>
    public string? Medication { get; set; }

    public string? CarriedBy { get; set; }

    public string? Prevention { get; set; }

    public string? Devices { get; set; }

    public string? Supports { get; set; }

    /// <summary>What staff do besides in an evacuation, or on an outing.</summary>
    public string? Away { get; set; }

    public string? Consulted { get; set; }

    public string? Note { get; set; }

    /// <summary>
    /// The last day the medication at the centre is good for. Not a part of what a parent agrees to: it
    /// changes when they bring a new one.
    /// </summary>
    public DateOnly? MedicationExpiresOn { get; set; }

    /// <summary>The one this took the place of.</summary>
    public Guid? ReplacesId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public required string CreatedByName { get; set; }

    public Guid? CreatedByUserId { get; set; }

    /// <summary>When the family was last reminded to read it.</summary>
    public DateTimeOffset? RemindedAtUtc { get; set; }

    /// <summary>When a director ended it, or put another in its place.</summary>
    public DateTimeOffset? EndedAtUtc { get; set; }

    public string? EndedByName { get; set; }

    /// <summary>What a parent agrees to and staff read.</summary>
    public IndividualPlanContent ToContent() => new(
        SevereAllergy, MedicalNeed, Condition, Signs, Steps, Medication, CarriedBy, Prevention, Devices, Supports, Away, Consulted, Note);

    /// <summary>A plan that says this, as written by <paramref name="createdByName"/>.</summary>
    public static IndividualPlan From(
        IndividualPlanContent content, Guid id, Guid organisationId, Guid childId, DateOnly? medicationExpiresOn, DateTimeOffset createdAtUtc, string createdByName)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new IndividualPlan
        {
            Id = id,
            OrganisationId = organisationId,
            ChildId = childId,
            SevereAllergy = content.SevereAllergy,
            MedicalNeed = content.MedicalNeed,
            Condition = content.Condition,
            Signs = content.Signs,
            Steps = content.Steps,
            Medication = content.Medication,
            CarriedBy = content.CarriedBy,
            Prevention = content.Prevention,
            Devices = content.Devices,
            Supports = content.Supports,
            Away = content.Away,
            Consulted = content.Consulted,
            Note = content.Note,
            MedicationExpiresOn = medicationExpiresOn,
            CreatedAtUtc = createdAtUtc,
            CreatedByName = createdByName,
        };
    }
}

/// <summary>
/// That a child's parent agreed to a plan (gaps in the plan, task 6): in the app by typing their name, or
/// on paper, typed in by a director. Rows are never changed or deleted; agreeing again a year later is a
/// new one.
/// </summary>
public class IndividualPlanAgreement : ITenantOwned
{
    public const int MaxRelationshipLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid PlanId { get; set; }

    /// <summary>The name they signed with, as typed.</summary>
    public required string SignedByName { get; set; }

    /// <summary>Who they are to the child, when they signed in the app: "Mother".</summary>
    public string? SignedByRelationship { get; set; }

    /// <summary>The day they signed, in the centre's calendar.</summary>
    public DateOnly SignedOn { get; set; }

    /// <summary>The parent's account, when they signed in the app. No foreign key: the agreement outlives it.</summary>
    public Guid? SignedByUserId { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    /// <summary>The director who typed in a form signed on paper; null when the parent signed in the app.</summary>
    public string? RecordedByName { get; set; }

    public Guid? RecordedByUserId { get; set; }

    public IndividualPlanAgreed ToAgreed() => new(SignedOn, RecordedAtUtc, SignedByName, SignedByRelationship, RecordedByName);
}

/// <summary>
/// That a staff member read a child's plan (gaps in the plan, task 6): on the classroom tablet, unlocked
/// with their own PIN, or as a director wrote down. Rows are never changed or deleted.
/// </summary>
public class IndividualPlanReading : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid PlanId { get; set; }

    public Guid StaffMemberId { get; set; }

    public StaffMember StaffMember { get; set; } = null!;

    public DateTimeOffset ReadAtUtc { get; set; }

    /// <summary>The director who wrote down that they read it; null when they said so themselves on a tablet.</summary>
    public string? RecordedByName { get; set; }
}
