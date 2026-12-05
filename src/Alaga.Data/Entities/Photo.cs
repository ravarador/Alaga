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

    public List<PhotoLike> Likes { get; set; } = [];

    public List<PhotoComment> Comments { get; set; } = [];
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

/// <summary>
/// A guardian's like on a photo of their child (Milestone 1.4, task 4). It belongs to the child's
/// family: the centre's staff and that child's guardians see it, other families in the photo don't.
/// </summary>
public class PhotoLike : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid PhotoId { get; set; }

    public Photo Photo { get; set; } = null!;

    /// <summary>The child whose photo the guardian liked: whose family it belongs to.</summary>
    public Guid ChildId { get; set; }

    /// <summary>The guardian's account. One like per account, photo and child.</summary>
    public Guid UserId { get; set; }

    /// <summary>The guardian's name as the centre knows them, kept as it was.</summary>
    public required string Name { get; set; }

    public DateTimeOffset LikedAtUtc { get; set; }
}

/// <summary>
/// A guardian's comment on a photo of their child (Milestone 1.4, task 4). Seen, like a
/// <see cref="PhotoLike"/>, by the centre's staff and that child's guardians only.
/// </summary>
public class PhotoComment : ITenantOwned
{
    public const int MaxTextLength = 500;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid PhotoId { get; set; }

    public Photo Photo { get; set; } = null!;

    /// <summary>The child whose photo the guardian commented on: whose family it belongs to.</summary>
    public Guid ChildId { get; set; }

    public Guid UserId { get; set; }

    /// <summary>The guardian's name as the centre knows them, kept as it was.</summary>
    public required string Name { get; set; }

    public required string Text { get; set; }

    public DateTimeOffset CommentedAtUtc { get; set; }
}
