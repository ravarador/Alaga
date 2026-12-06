namespace Alaga.Data.Entities;

/// <summary>
/// Someone asked to create an organisation on the public sign-up page (Milestone 4.1, task 1),
/// and hasn't yet opened the link emailed to them. Nothing else is made until they do: the link
/// proves the email address is theirs, and then the organisation and its owner are created.
/// Belongs to no organisation, as there is none yet. The link holds a random secret; only its
/// SHA-256 is kept. A request is deleted a week after it was made, used or not.
/// </summary>
public class SignUpRequest
{
    public const int MaxOrganisationNameLength = 200;

    public const int MaxOwnerNameLength = 200;

    public const int MaxEmailLength = 256;

    public Guid Id { get; set; }

    /// <summary>The organisation's name, as they typed it.</summary>
    public required string OrganisationName { get; set; }

    /// <summary>Their own name, for their account and the audit log.</summary>
    public required string OwnerName { get; set; }

    public required string Email { get; set; }

    /// <summary>The SHA-256 of the emailed link's secret.</summary>
    public required byte[] LinkHash { get; set; }

    public DateTimeOffset RequestedAtUtc { get; set; }

    /// <summary>The link stops working at this time.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>When the link was used to create the organisation; it works once.</summary>
    public DateTimeOffset? UsedAtUtc { get; set; }

    /// <summary>
    /// The organisation the link created (or is creating). Not named OrganisationId: the request
    /// belongs to no organisation, and that name marks tenant data.
    /// </summary>
    public Guid? CreatedOrganisationId { get; set; }
}
