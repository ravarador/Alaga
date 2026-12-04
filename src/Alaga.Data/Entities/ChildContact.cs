using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// How a contact is linked to one child: their relationship, whether they are a guardian, an
/// emergency contact, and whether they may pick the child up. A contact marked
/// <see cref="PickupPermission.MayNotPickUp"/> shows a red flag on the child's card and is
/// refused at check-out (Milestone 1.2).
/// </summary>
public class ChildContact : ITenantOwned
{
    public const int MaxRelationshipLength = 100;

    public const int MaxNoteLength = 500;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    public Child Child { get; set; } = null!;

    public Guid ContactId { get; set; }

    public Contact Contact { get; set; } = null!;

    /// <summary>For example "Mother", "Grandfather", "Neighbour".</summary>
    public required string Relationship { get; set; }

    /// <summary>A parent or legal guardian, who sees the child's records once they sign in.</summary>
    public bool IsGuardian { get; set; }

    public bool IsEmergencyContact { get; set; }

    public PickupPermission Pickup { get; set; }

    /// <summary>Why, for a restriction: for example "Court order of March 3, 2026, copy in file".</summary>
    public string? PickupNote { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}

/// <summary>Whether a contact may collect a child.</summary>
public enum PickupPermission
{
    /// <summary>Staff may release the child to this person.</summary>
    MayPickUp,

    /// <summary>Not on the pickup list: staff ask a guardian first.</summary>
    NotOnPickupList,

    /// <summary>Must never be given the child, for example by court order. Shows a red flag.</summary>
    MayNotPickUp,
}
