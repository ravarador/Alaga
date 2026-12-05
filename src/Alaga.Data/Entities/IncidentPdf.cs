using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// The signed incident report as a PDF, kept in the child's file (Milestone 1.6, task 2; audit
/// M7): made once, when a guardian signs, from the report as it was signed. Never changed or
/// deleted, which the database enforces. Kept in the database, so the nightly backup has it.
/// </summary>
public class IncidentPdf : ITenantOwned
{
    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    /// <summary>The signed report. One PDF per report.</summary>
    public Guid IncidentId { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>The PDF file.</summary>
    public required byte[] Content { get; set; }
}
