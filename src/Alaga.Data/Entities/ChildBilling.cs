using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// How a child is billed at a centre from a month on, where it differs from what Alaga works out by
/// itself (Alberta plan, task 13): who pays, which fee, a lower amount, their last day, or no invoice at
/// all. The latest row that has started stands. Never changed or deleted: a change is a new row, so an
/// earlier month keeps what applied to it.
/// </summary>
public class ChildBilling : ITenantOwned
{
    public const int MaxReasonLength = 300;

    public const int MaxRecordedByLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>The first month it applies, as its first day.</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>Who the invoice goes to, or null for the guardian Alaga picks.</summary>
    public Guid? PayerContactId { get; set; }

    /// <summary>The fee chosen by hand, or null to follow the child's usual week.</summary>
    public Guid? FeeId { get; set; }

    /// <summary>What this child pays a month instead of the price list's amount, for example a staff discount.</summary>
    public decimal? OwnAmount { get; set; }

    /// <summary>Nobody gets an invoice for this child, for example when another ministry pays the whole fee.</summary>
    public bool NoInvoice { get; set; }

    /// <summary>Why, for an amount of their own or no invoice.</summary>
    public string? Reason { get; set; }

    /// <summary>The child's last day of care, once it is known: that month's fee follows the hours until then.</summary>
    public DateOnly? LastDay { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}

/// <summary>
/// That a family chose an optional service charged each month (Alberta plan, task 13). The province's
/// funding guide says "parents must opt in", so it keeps who agreed and when. Never changed or deleted,
/// only stopped once.
/// </summary>
public class ServiceChoice : ITenantOwned
{
    public const int MaxNameLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    public Guid FeeId { get; set; }

    /// <summary>The first month it is charged, as its first day.</summary>
    public DateOnly FirstMonth { get; set; }

    /// <summary>The last month it is charged, once it was stopped. Before <see cref="FirstMonth"/> when it never is.</summary>
    public DateOnly? LastMonth { get; set; }

    /// <summary>The parent who agreed to it.</summary>
    public required string AgreedByName { get; set; }

    public DateOnly AgreedOn { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public DateTimeOffset? StoppedAtUtc { get; set; }

    public string? StoppedByName { get; set; }
}

/// <summary>
/// The Child Care Subsidy a province pays the centre for a child, for the months of the family's approval
/// letter (Alberta plan, task 13). It comes off the child's fee on the invoice. Never changed or deleted,
/// only taken back once.
/// </summary>
public class ChildSubsidy : ITenantOwned
{
    public const int MaxNameLength = 200;

    public const int MaxReferenceLength = 100;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid ChildId { get; set; }

    /// <summary>The first month approved, as its first day.</summary>
    public DateOnly FirstMonth { get; set; }

    /// <summary>The last month approved, as its first day.</summary>
    public DateOnly LastMonth { get; set; }

    /// <summary>Dollars a month.</summary>
    public decimal Amount { get; set; }

    /// <summary>The number on the approval letter, if the centre keeps it.</summary>
    public string? Reference { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }
}
