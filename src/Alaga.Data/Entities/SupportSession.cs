using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// Someone at Alaga who may open support sessions (Milestone 4.5, task 1). Not a customer's
/// role: support staff hold no organisation of their own, and see a customer's data only through
/// an open <see cref="SupportSession"/>.
/// </summary>
public class SupportStaffMember
{
    public Guid UserId { get; set; }

    public AlagaUser User { get; set; } = null!;

    public DateTimeOffset AddedAtUtc { get; set; }
}

/// <summary>
/// A support session into one centre of a customer (Milestone 4.5, task 1): who opened it, why,
/// and until when. While it is open, the support person works in that centre as its director
/// would, and every change they make is in the organisation's audit log under their name. The
/// centre's managers are emailed when it opens and see it on their pages until it ends. Rows are
/// never deleted, and a session is only ended, once, so the record of who went in stays as it was.
/// </summary>
public class SupportSession : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxReasonLength = 1000;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Centre Centre { get; set; } = null!;

    /// <summary>The support person's account.</summary>
    public Guid SupportUserId { get; set; }

    /// <summary>The support person's name as it was when they opened the session.</summary>
    public required string SupportName { get; set; }

    /// <summary>Why the session was opened, as the support person wrote it; shown to the centre.</summary>
    public required string Reason { get; set; }

    public DateTimeOffset OpenedAtUtc { get; set; }

    /// <summary>When the session ends by itself, if no one ends it sooner.</summary>
    public DateTimeOffset EndsAtUtc { get; set; }

    /// <summary>When it was ended early, and by whom.</summary>
    public DateTimeOffset? EndedAtUtc { get; set; }

    public string? EndedByName { get; set; }

    /// <summary>Whether the session still lets the support person in at <paramref name="nowUtc"/>.</summary>
    public bool IsOpenAt(DateTimeOffset nowUtc) => EndedAtUtc is null && nowUtc < EndsAtUtc;
}
