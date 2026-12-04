using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A child enrolled at a centre. The room is the one the child is usually in; the database
/// refuses a centre or room from another organisation, and a room from another centre.
/// </summary>
public class Child : ITenantOwned
{
    public const int MaxNameLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    /// <summary>The child's usual room, or none while they are waiting for a place.</summary>
    public Guid? RoomId { get; set; }

    public Room? Room { get; set; }

    public required string FirstName { get; set; }

    public required string LastName { get; set; }

    /// <summary>The name the child goes by, if it differs from their first name.</summary>
    public string? PreferredName { get; set; }

    public DateOnly DateOfBirth { get; set; }

    /// <summary>The first day of care, as a date in the centre's time zone.</summary>
    public DateOnly? StartDate { get; set; }

    /// <summary>The profile photo in the photo store, if there is one. Shown only through short-lived links.</summary>
    public Guid? ProfilePhotoId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public List<ChildContact> Contacts { get; } = [];

    public List<HealthAlert> HealthAlerts { get; } = [];

    /// <summary>The name to show: the preferred name if there is one, then the last name.</summary>
    public string DisplayName => $"{(string.IsNullOrWhiteSpace(PreferredName) ? FirstName : PreferredName)} {LastName}";
}
