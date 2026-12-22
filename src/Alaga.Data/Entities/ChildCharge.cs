using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// A charge or a credit for one child that isn't by the month (Alberta plan, task 14): a field trip the
/// family agreed to, a late pick-up, a deposit, an amount given back. It goes on the first invoice made
/// for its month or a later one. Never changed or deleted; it can be taken back once, while no invoice
/// has it.
/// </summary>
public class ChildCharge : ITenantOwned
{
    public const int MaxNoteLength = 100;

    public const int MaxRecordedByLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public Guid ChildId { get; set; }

    public ChargeKind Kind { get; set; }

    /// <summary>The service on the price list, for one charged each time. Null for every other kind.</summary>
    public Guid? FeeId { get; set; }

    /// <summary>What the family reads beside it, for example "Calgary Zoo". A credit always says what it is for.</summary>
    public string? Note { get; set; }

    /// <summary>The day it is for, which decides the first month whose invoice can have it.</summary>
    public DateOnly ChargedOn { get; set; }

    /// <summary>Dollars. Below zero for a credit.</summary>
    public decimal Amount { get; set; }

    /// <summary>The parent who agreed to a service, which the province's grant asks for ("parents must opt in").</summary>
    public string? AgreedByName { get; set; }

    public DateOnly? AgreedOn { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public DateTimeOffset? TakenBackAtUtc { get; set; }

    public string? TakenBackByName { get; set; }
}

/// <summary>
/// What a one-time charge is for. After the service, the fees that Alberta's Affordability Grant Funding
/// Guide (June 2026), appendix D, figure 7, names as outside the grant and allowed.
/// </summary>
public enum ChargeKind
{
    /// <summary>An optional service on the price list that is charged each time, such as a field trip.</summary>
    Service,

    LatePickUp,
    LatePayment,
    InsufficientFunds,
    CreditCard,

    /// <summary>Once, when a child starts. The guide allows none that comes back every year.</summary>
    Registration,

    Deposit,

    /// <summary>Holding a child's space while they are away.</summary>
    Holding,

    /// <summary>Leaving without the notice the centre asks for.</summary>
    Termination,

    /// <summary>A society's or a fundraising fee.</summary>
    Fundraising,

    /// <summary>An amount given back to the family, for example a fee over the province's limit.</summary>
    Credit,
}
