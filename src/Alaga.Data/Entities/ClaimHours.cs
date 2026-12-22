using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>What hours entered by hand on a claim are (Alberta plan, task 11).</summary>
public enum ClaimHoursKind
{
    /// <summary>A child's attendance, such as a day a check-out was forgotten.</summary>
    Attendance,

    /// <summary>An educator's childcare hours, such as a paid staff meeting after closing.</summary>
    Childcare,

    /// <summary>A program supervisor's administrative hours.</summary>
    Administrative,

    /// <summary>A salaried educator's paid vacation.</summary>
    Vacation,
}

/// <summary>
/// Hours added to a month's claim by hand, or taken off it, with the reason (Alberta plan, task 11):
/// what the check-ins and the time clock can't know. They belong to one child or one educator. A row
/// is never changed or deleted, but it can be taken back once, and then it no longer counts.
/// </summary>
public class ClaimHours : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxReasonLength = 300;

    /// <summary>The hours in the longest month: no entry is larger, either way.</summary>
    public const int MaxMinutes = 31 * 24 * 60;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The first day of the claim's month, in the centre's own calendar.</summary>
    public DateOnly Month { get; set; }

    public ClaimHoursKind Kind { get; set; }

    /// <summary>The child, for <see cref="ClaimHoursKind.Attendance"/>.</summary>
    public Guid? ChildId { get; set; }

    /// <summary>The educator, for the other kinds.</summary>
    public Guid? StaffMemberId { get; set; }

    /// <summary>Added when above zero, taken off when below.</summary>
    public int Minutes { get; set; }

    public required string Reason { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }
}
