using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A hazard found at a centre (Milestone 3.5, task 5): where it is, what it is, and what has been
/// or will be done to remove it or reduce the risk. From January 1, 2027, O. Reg. 137/15, s. 24.3
/// (added by O. Reg. 197/26) asks the licensee to make best efforts to remove or reduce the risks
/// of hazards at the premises, and to tell the parents of enrolled children about a hazard and the
/// steps taken, except a hazard commonly found at a centre and managed by standard safety measures
/// (<see cref="IsCommon"/>). Never changed or deleted: what happens next is a <see cref="HazardStep"/>.
/// </summary>
public class Hazard : ITenantOwned
{
    public const int MaxLocationLength = 200;

    public const int MaxDescriptionLength = 1000;

    public const int MaxStepsLength = 2000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>Where it is: "Outdoor play space, by the north gate".</summary>
    public required string Location { get; set; }

    public required string Description { get; set; }

    /// <summary>What has been or will be done to remove it or reduce the risk.</summary>
    public required string Steps { get; set; }

    /// <summary>Commonly found at a centre and managed by standard safety measures (s. 24.3(3)): no notice to parents is needed.</summary>
    public bool IsCommon { get; set; }

    /// <summary>The day it was found, at the centre.</summary>
    public DateOnly FoundOn { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}

/// <summary>What happened next to a hazard.</summary>
public enum HazardStepKind
{
    /// <summary>The families were told, with the announcement's text (s. 24.3(2)). Once.</summary>
    FamiliesTold,

    /// <summary>More was done, or something changed. Any number.</summary>
    Update,

    /// <summary>The hazard is gone, or its risk managed for good. Once.</summary>
    Removed,
}

/// <summary>A step on a hazard (Milestone 3.5, task 5). Never changed or deleted.</summary>
public class HazardStep : ITenantOwned
{
    public const int MaxNoteLength = 4000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid HazardId { get; set; }

    public HazardStepKind Kind { get; set; }

    /// <summary>What was told or done: for <see cref="HazardStepKind.FamiliesTold"/>, the text the families were sent.</summary>
    public required string Note { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}
