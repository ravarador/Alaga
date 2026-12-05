using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A photo taken at a centre and tagged with the children in it (Milestone 1.4, task 2). The image
/// itself is in the photo store (<c>IPhotoStore</c>), never in a public folder, under this id. It
/// shows in each tagged child's daily report; whether a family may see it is decided when they
/// look, from the photo consent of every child in it (task 3).
/// </summary>
public class Photo : ITenantOwned
{
    public const int MaxCaptionLength = 300;

    /// <summary>Made on the device, so sending the same photo twice is safe.</summary>
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The room it was taken in, when taken from a room's screen.</summary>
    public Guid? RoomId { get; set; }

    public string? Caption { get; set; }

    /// <summary>When it was taken, by the device's clock.</summary>
    public DateTimeOffset TakenAtUtc { get; set; }

    public DateTimeOffset ReceivedAtUtc { get; set; }

    /// <summary>The signed-in account that sent it: a staff member's own login, or none for a tablet.</summary>
    public Guid? RecordedByUserId { get; set; }

    /// <summary>The classroom tablet it was taken on, if any.</summary>
    public Guid? TabletId { get; set; }

    /// <summary>The staff member who unlocked the tablet it was taken on, if any.</summary>
    public Guid? RecordedByStaffMemberId { get; set; }

    public List<PhotoTag> Tags { get; set; } = [];
}

/// <summary>One child in a photo.</summary>
public class PhotoTag : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid PhotoId { get; set; }

    public Photo Photo { get; set; } = null!;

    public Guid ChildId { get; set; }
}
