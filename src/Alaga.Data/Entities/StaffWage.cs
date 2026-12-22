using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// What an educator is paid an hour, from a given day, for Alberta's monthly claim (Alberta plan,
/// task 11). The claim asks for "the current rate of the employer-paid wage for each staff, not
/// including the wage top-up" (Funding Guide for Early Childhood Educator Workforce Supports, April
/// 2026, "Program accountability"). Rows are never changed or deleted: a raise is a new row, and the
/// latest one starting on or before a day applies.
/// </summary>
public class StaffWage : ITenantOwned
{
    public const int MaxNameLength = 200;

    /// <summary>More than any educator is paid, so a slipped decimal point is caught.</summary>
    public const decimal MaxHourlyRate = 200m;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid StaffMemberId { get; set; }

    /// <summary>The first day this wage applies, local to the centre.</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>Dollars an hour, before the province's top-up.</summary>
    public decimal HourlyRate { get; set; }

    /// <summary>
    /// On a salary, so paid as usual while on vacation. Only then can vacation hours be claimed (the
    /// same guide, "Vacation time").
    /// </summary>
    public bool IsSalaried { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}
