using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// An allergy, medical condition or dietary need of one child. Every alert shows as a badge
/// wherever the child appears; a severe one, such as an anaphylactic allergy, in red.
/// </summary>
/// <remarks>
/// O. Reg. 137/15, s. 39(1), item 3 requires an individualized plan for each child with an
/// anaphylactic allergy, and s. 39.1(1) one for each child with medical needs (checked on e-Laws,
/// Dec 4, 2026). The plan itself is a document; this alert says what the child has and what staff
/// do, and the plan is attached with the child's documents in a later milestone.
/// </remarks>
public class HealthAlert : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxInstructionsLength = 1000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    public Child Child { get; set; } = null!;

    public HealthAlertKind Kind { get; set; }

    /// <summary>For example "Peanuts", "Asthma", "No pork".</summary>
    public required string Name { get; set; }

    /// <summary>Life-threatening, such as anaphylaxis: shown in red, first.</summary>
    public bool IsSevere { get; set; }

    /// <summary>What staff do: for example "EpiPen in the red bag on the coat hook".</summary>
    public string? Instructions { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}

public enum HealthAlertKind
{
    Allergy,
    MedicalCondition,
    DietaryNeed,
}
