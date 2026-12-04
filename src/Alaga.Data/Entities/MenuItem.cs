using Alaga.Data.Tenancy;
using Alaga.Ratios;

namespace Alaga.Data.Entities;

/// <summary>
/// One meal on a centre's menu on one day (Milestone 1.3, task 3): what is served for lunch on
/// Monday, for example. A director enters or uploads a week at a time; on the classroom tablet the
/// day's menu pre-fills meal entries, so the educator picks only how much was eaten. A centre has at
/// most one item for each meal on a day, which the database enforces. Unlike report entries, a menu
/// item is changed in place; each change is in the audit log.
/// </summary>
public class MenuItem : ITenantOwned
{
    /// <summary>The longest food description.</summary>
    public const int MaxFoodLength = 200;

    public Guid Id { get; set; }

    public Guid OrganisationId { get; set; }

    public Guid CentreId { get; set; }

    /// <summary>The day, in the centre's own calendar.</summary>
    public DateOnly Date { get; set; }

    public MealKind Meal { get; set; }

    /// <summary>What is served, for example "Chicken, rice and peas".</summary>
    public required string Food { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}
