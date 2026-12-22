using Alaga.Data.Entities;

namespace Alaga.Data.Rules;

/// <summary>
/// What a centre with Alberta's Child Care Affordability Grant may charge parents, from the province's
/// Funding Guide (June 2026, version 5.1), read on Dec 22, 2026. The ids are fixed so the migration can
/// seed them. A new agreement is a new row in a new migration, never an edit here.
/// </summary>
public static class AlbertaFeeRules
{
    /// <summary>
    /// The 2026/27 agreement: the guide has new fees for programs licensed "on or after April 1, 2026" and
    /// speaks of "the period ending March 31, 2027". Table 1, "Flat Monthly Parent Fees": "no more than
    /// $326.25 per month" for 100 hours or more and "no more than $230 per month" for 50 to 99 hours, in
    /// daycares and in out-of-school care for kindergarten-age children who need care in school hours.
    /// Under 50 hours, "Parent Fee is set by the Program". "Preschools must reduce the fees they collect
    /// from parents by up to $100 per child per month".
    /// </summary>
    public static ParentFeeRule Agreement2026 { get; } = new()
    {
        Id = new("7a1c3f0e-5b2d-4e61-9f0a-202604010000"),
        Province = Provinces.Alberta,
        EffectiveFrom = new DateOnly(2026, 4, 1),
        EffectiveTo = new DateOnly(2027, 3, 31),
        FullTimeLimit = 326.25m,
        PartTimeLimit = 230m,
        PreschoolReduction = 100m,
        Source = "https://open.alberta.ca/publications/alberta-child-care-affordability-grant-funding-guide",
    };
}
