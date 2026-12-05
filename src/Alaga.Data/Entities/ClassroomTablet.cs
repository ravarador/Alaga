using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A device a director registered as a classroom tablet for one centre (Milestone 1.2, task 4;
/// docs/design/phase-1-spike.md, section 5). Staff PINs work only on a registered tablet of their
/// own centre. The tablet holds a secret in a cookie; only its SHA-256 hash is stored, so the
/// database alone can't be used to pose as the tablet. Revoking keeps the row, with when and by whom.
/// </summary>
public class ClassroomTablet : ITenantOwned
{
    public const int MaxNameLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    /// <summary>What staff call it, for example "Busy Bees tablet".</summary>
    public required string Name { get; set; }

    /// <summary>The SHA-256 hash of the secret in the tablet's cookie.</summary>
    public required byte[] SecretHash { get; set; }

    public DateTimeOffset RegisteredAtUtc { get; set; }

    /// <summary>The director who registered it. No foreign key: the record outlives the account.</summary>
    public Guid? RegisteredByUserId { get; set; }

    /// <summary>When it was revoked, or null while it works.</summary>
    public DateTimeOffset? RevokedAtUtc { get; set; }

    public Guid? RevokedByUserId { get; set; }

    public const int MaxPushIdLength = 256;

    /// <summary>
    /// The app tablet's Firebase installation ID, which push notifications are sent to (Milestone 1.7,
    /// task 6), or null when the tablet hasn't given one (a web tablet never does).
    /// </summary>
    public string? PushId { get; set; }

    /// <summary>When the app last gave its push ID.</summary>
    public DateTimeOffset? PushIdUpdatedAtUtc { get; set; }

    public bool IsRevoked => RevokedAtUtc is not null;
}
