using Alaga.Data.Tenancy;

namespace Alaga.Data.Entities;

/// <summary>
/// One line of a centre's price list (Alberta plan, task 12): care by the month, or an optional service
/// a family can choose. Its prices are rows of their own (<see cref="FeePrice"/>), each from a month, so
/// an earlier month keeps the price it had. A line is never deleted; it can end with a month.
/// </summary>
public class CentreFee : ITenantOwned
{
    public const int MaxNameLength = 100;

    public const int MaxRecordedByLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    public FeeKind Kind { get; set; }

    /// <summary>
    /// What the centre calls it, for example "After school only" or "Hot lunch". Null for daycare's three
    /// fees, which a centre has once each and the hours decide.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>An optional service charged each time instead of each month, such as a field trip.</summary>
    public bool IsEachTime { get; set; }

    /// <summary>The last month it is charged, as its first day, once the centre has stopped offering it.</summary>
    public DateOnly? LastMonth { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }

    public List<FeePrice> Prices { get; } = [];
}

/// <summary>
/// What a fee is for. The first five are care by the month; the rest are the kinds of optional service
/// in Alberta's Affordability Grant Funding Guide (June 2026), appendix D, figure 5.
/// </summary>
public enum FeeKind
{
    /// <summary>Daycare, or care in school hours for a child in part-time kindergarten: 100 hours a month or more.</summary>
    FullTime,

    /// <summary>The same for 50 to 99 hours.</summary>
    PartTime,

    /// <summary>The same for fewer than 50 hours, which the grant doesn't cover: the centre sets its own fee.</summary>
    UnderFiftyHours,

    /// <summary>Out-of-school care, which the grant doesn't cover.</summary>
    OutOfSchool,

    /// <summary>Preschool care: the centre's own fee, which the grant reduces.</summary>
    Preschool,

    FieldTrips,
    Meals,
    Transportation,
    OvernightCare,
    DiapersAndSunscreen,
    ExtendedHours,
    CulturalActivities,
    ExperientialLearning,
    SpecializedClasses,

    /// <summary>Another service that is optional for the parent. The guide's list is of examples.</summary>
    OtherService,
}

/// <summary>The price of a fee from a month on (Alberta plan, task 12). Never changed or deleted: a new price is a new row.</summary>
public class FeePrice : ITenantOwned
{
    public const int MaxRecordedByLength = 200;

    /// <summary>More than this is taken for a typing mistake.</summary>
    public const decimal MaxAmount = 5000m;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid FeeId { get; set; }

    /// <summary>The first month it applies, as its first day.</summary>
    public DateOnly StartsOn { get; set; }

    /// <summary>Dollars a month, or each time.</summary>
    public decimal Amount { get; set; }

    public DateTimeOffset RecordedAtUtc { get; set; }

    public required string RecordedByName { get; set; }
}
