using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// That a centre sent its claim for a month to the province, and what the worksheet said that day
/// (Alberta plan, task 11). Alaga doesn't send the claim: a person types it into the province's
/// portal and records it here. A month's first row is the claim; a later one is an adjustment asked
/// for after something changed. The latest row that wasn't taken back stands. A row is never changed
/// or deleted, but it can be taken back once, if it was recorded by mistake.
/// </summary>
public class MonthlyClaim : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxReferenceLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The first day of the month claimed, in the centre's own calendar.</summary>
    public DateOnly Month { get; set; }

    /// <summary>The day it was sent, local to the centre.</summary>
    public DateOnly SentOn { get; set; }

    /// <summary>The number the portal gave it, if there was one.</summary>
    public string? Reference { get; set; }

    /// <summary>
    /// The children's hours, and the educators' hours and wages, as the worksheet had them: JSON the
    /// website writes and reads, so a later correction can be compared with what was sent.
    /// </summary>
    public required string Lines { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }
}
