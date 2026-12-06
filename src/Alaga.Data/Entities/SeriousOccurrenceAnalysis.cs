using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// The director's yearly analysis of a centre's serious occurrences (Milestone 3.5, task 6): the
/// patterns they see and what will be done, for a calendar year, for the program adviser to review.
/// Never changed or deleted: a new one replaces it, and the earlier is kept.
/// </summary>
public class SeriousOccurrenceAnalysis : ITenantOwned
{
    public const int MaxTextLength = 4000;

    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The calendar year analysed, by the day each occurrence happened at the centre.</summary>
    public int Year { get; set; }

    /// <summary>The patterns the director sees.</summary>
    public required string Patterns { get; set; }

    /// <summary>What will be done about them.</summary>
    public required string Actions { get; set; }

    public DateTimeOffset PreparedAtUtc { get; set; }

    public required string PreparedByName { get; set; }
}
