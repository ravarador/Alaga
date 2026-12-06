using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>Which of a centre's documents families read and sign (Milestone 2.6, task 2).</summary>
public enum DocumentKind
{
    /// <summary>O. Reg. 137/15, s. 45: given to a family when their child starts and whenever it changes.</summary>
    ParentHandbook,

    /// <summary>O. Reg. 137/15, s. 46: the centre's program statement, which s. 45(1)(b) puts in the handbook.</summary>
    ProgramStatement,
}

/// <summary>
/// One version of a centre's parent handbook or program statement, as a PDF (Milestone 2.6, task
/// 2). A change is a new version, which families sign again; a version is never changed or deleted
/// (the database refuses), so what each family signed stays as they saw it.
/// </summary>
public class CentreDocument : ITenantOwned
{
    public const int MaxTitleLength = 200;

    public const int MaxNoteLength = 500;

    public const int MaxFileNameLength = 200;

    /// <summary>The largest PDF taken: a handbook with pictures is a few megabytes.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public DocumentKind Kind { get; set; }

    /// <summary>1 for the first version of the kind at the centre, then 2, 3 and on.</summary>
    public int Version { get; set; }

    public required string Title { get; set; }

    /// <summary>What changed from the version before, for families, if the centre says.</summary>
    public string? Note { get; set; }

    public required string FileName { get; set; }

    public required byte[] Content { get; set; }

    /// <summary>The SHA-256 of <see cref="Content"/>, which the signature names in the audit log.</summary>
    public required byte[] Sha256 { get; set; }

    public DateTimeOffset PublishedAtUtc { get; set; }

    public required string PublishedByName { get; set; }
}

/// <summary>
/// A family member's signature that they read one version of a centre document (Milestone 2.6,
/// task 2): their account, the name they typed, and when. Never changed or deleted.
/// </summary>
public class DocumentAcknowledgement : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid DocumentId { get; set; }

    public CentreDocument Document { get; set; } = null!;

    public Guid UserId { get; set; }

    public required string SignedByName { get; set; }

    public DateTimeOffset SignedAtUtc { get; set; }
}
