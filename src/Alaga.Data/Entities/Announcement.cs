using System.ComponentModel.DataAnnotations;
using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A notice from a centre to its families (Milestone 1.5, task 2): to everyone at the centre, or
/// to one room. It goes now or at a local time in the centre's time zone. When it goes, the
/// children it reaches are recorded as <see cref="AnnouncementRecipient"/> rows, and their
/// guardians see it on their page and get it by email. A scheduled one can be cancelled before it
/// goes; once sent it isn't changed.
/// </summary>
public class Announcement : ITenantOwned
{
    public const int MaxTitleLength = 200;

    public const int MaxTextLength = 4000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The room whose families get it, or null for everyone at the centre.</summary>
    public Guid? RoomId { get; set; }

    public required string Title { get; set; }

    public required string Text { get; set; }

    /// <summary>When it goes, as a local time in <see cref="TimeZoneId"/> (a future local time, so not UTC).</summary>
    public DateTime SendAtLocal { get; set; }

    /// <summary>The centre's time zone when it was written, which <see cref="SendAtLocal"/> is in.</summary>
    public required string TimeZoneId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    public Guid? CreatedByUserId { get; set; }

    /// <summary>Who wrote it, as shown to families, kept as it was.</summary>
    public required string CreatedByName { get; set; }

    /// <summary>
    /// When it went, or null. A concurrency check: two servers can't both send it, and it can't be
    /// sent and cancelled at once.
    /// </summary>
    [ConcurrencyCheck]
    public DateTimeOffset? SentAtUtc { get; set; }

    /// <summary>When it was cancelled before it went, or null. A concurrency check, as <see cref="SentAtUtc"/>.</summary>
    [ConcurrencyCheck]
    public DateTimeOffset? CancelledAtUtc { get; set; }

    public string? CancelledByName { get; set; }

    /// <summary>How many guardians' email addresses it was sent to, once sent.</summary>
    public int? EmailCount { get; set; }

    public List<AnnouncementRecipient> Recipients { get; set; } = [];
}

/// <summary>A child whose family an <see cref="Announcement"/> reached, recorded when it went.</summary>
public class AnnouncementRecipient : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid AnnouncementId { get; set; }

    public Announcement Announcement { get; set; } = null!;

    public Guid ChildId { get; set; }
}
