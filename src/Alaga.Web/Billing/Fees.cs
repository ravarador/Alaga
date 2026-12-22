using System.Globalization;
using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Identity;

namespace Alaga.Web.Billing;

/// <summary>
/// Who may open a centre's fees and invoices: the roles that see Billing, at their own centres. The pages
/// show a child's name, fee and payer and nothing else of their record, as billing admins see no more
/// (<see cref="AppAreas"/>).
/// </summary>
public static class BillingAccess
{
    public const string CentreNotFound = "That centre wasn't found.";

    /// <summary>Alberta is the one province whose fees Alaga knows. Ontario's wait for a pilot centre's price list (STATUS, 2.1).</summary>
    public static bool AppliesIn(string province) => province == Provinces.Alberta;

    public static bool CanOpen(ClaimsPrincipal user, Guid centreId) =>
        AlagaClaims.RolesOf(user).Any(r => AppAreas.Billing.Roles.Contains(r.Role) && (r.CentreId is null || r.CentreId == centreId));
}

/// <summary>A centre whose fees the person may open.</summary>
public sealed record BillingCentre(Guid Id, string Name);

/// <summary>The months of the billing pages, each as its first day.</summary>
public static class BillingCalendar
{
    /// <summary>How far ahead a price, a change or an invoice can be prepared.</summary>
    public const int MonthsAhead = 12;

    /// <summary>How far back a month can still be opened.</summary>
    public const int MonthsBack = 12;

    /// <summary>The day of the month from which a centre is taken to be preparing the next one.</summary>
    private const int NextMonthFrom = 20;

    /// <summary>The month to open first: this one, or the next from the 20th on.</summary>
    public static DateOnly DefaultMonth(DateOnly today) =>
        today.Day >= NextMonthFrom ? ClaimCalendar.MonthOf(today).AddMonths(1) : ClaimCalendar.MonthOf(today);

    /// <summary>The months a bill can be looked at, newest first: a year back, and two ahead.</summary>
    public static IReadOnlyList<DateOnly> MonthsToOpen(DateOnly today) =>
        [.. Enumerable.Range(-2, MonthsBack + 3).Select(ago => ClaimCalendar.MonthOf(today).AddMonths(-ago))];

    /// <summary>The months a change can start in, oldest first: from last month, for one that was forgotten.</summary>
    public static IReadOnlyList<DateOnly> MonthsToStart(DateOnly today) =>
        [.. Enumerable.Range(-1, MonthsAhead + 2).Select(ahead => ClaimCalendar.MonthOf(today).AddMonths(ahead))];

    /// <summary>"2027-01", as a page's address and a list's value have a month.</summary>
    public static string Text(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    public static DateOnly? Parse(string? value) =>
        DateOnly.TryParseExact(value + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month) ? month : null;
}

/// <summary>Dollars in words.</summary>
public static class Money
{
    /// <summary>"$1,250.00" or "-$100.00"; "1 250,00 $" in French.</summary>
    public static string Format(decimal amount) => Dates.IsFrench
        ? $"{amount.ToString("#,##0.00", Dates.French)} $"
        : $"{(amount < 0 ? "-" : "")}${Math.Abs(amount).ToString("#,##0.00", CultureInfo.InvariantCulture)}";

    /// <summary>"326.25", as a number field holds it.</summary>
    public static string Field(decimal? amount) => amount?.ToString("0.00", CultureInfo.InvariantCulture) ?? "";

    /// <summary>What was typed in a number field, or null when it is no number.</summary>
    public static decimal? Parse(object? value) =>
        decimal.TryParse(value?.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : null;

    public static bool IsInCents(decimal amount) => decimal.Round(amount, 2) == amount;
}

/// <summary>What a kind of fee is, in Alberta's terms.</summary>
public static class FeeKinds
{
    /// <summary>Daycare's three fees, in the order of their hours. A centre has each once, and the child's hours decide which applies.</summary>
    public static readonly IReadOnlyList<FeeKind> ByHours = [FeeKind.FullTime, FeeKind.PartTime, FeeKind.UnderFiftyHours];

    /// <summary>The kinds of optional service, in the order of the province's list, with "another" last.</summary>
    public static readonly IReadOnlyList<FeeKind> Services = [.. Enum.GetValues<FeeKind>().Where(IsService)];

    public static bool IsByHours(FeeKind kind) => ByHours.Contains(kind);

    public static bool IsService(FeeKind kind) => kind > FeeKind.Preschool;

    public static bool IsCare(FeeKind kind) => !IsService(kind);

    public static FeeKind Of(RegistrationBand band) => band switch
    {
        RegistrationBand.From100 => FeeKind.FullTime,
        RegistrationBand.From50To99 => FeeKind.PartTime,
        _ => FeeKind.UnderFiftyHours,
    };

    /// <summary>The most the province lets a centre with its grant charge a month, or null where it sets none.</summary>
    public static decimal? LimitOf(FeeKind kind, ParentFeeRule? rule) => kind switch
    {
        FeeKind.FullTime => rule?.FullTimeLimit,
        FeeKind.PartTime => rule?.PartTimeLimit,
        _ => null,
    };

    public static string Describe(FeeKind kind) => kind switch
    {
        FeeKind.FullTime => Words.Of("Full time: 100 hours a month or more"),
        FeeKind.PartTime => Words.Of("Part time: 50 to 99 hours a month"),
        FeeKind.UnderFiftyHours => Words.Of("Under 50 hours a month"),
        FeeKind.OutOfSchool => AgeGroupNames.Program(CareProgram.OutOfSchoolCare),
        FeeKind.Preschool => AgeGroupNames.Program(CareProgram.PreschoolCare),
        FeeKind.FieldTrips => Words.Of("Field trips"),
        FeeKind.Meals => Words.Of("Meals or snacks"),
        FeeKind.Transportation => Words.Of("Transportation"),
        FeeKind.OvernightCare => Words.Of("Overnight care"),
        FeeKind.DiapersAndSunscreen => Words.Of("Diapers or sunscreen"),
        FeeKind.ExtendedHours => Words.Of("Extended hours care"),
        FeeKind.CulturalActivities => Words.Of("Cultural activities"),
        FeeKind.ExperientialLearning => Words.Of("On-site experiential learning"),
        FeeKind.SpecializedClasses => Words.Of("Specialized classes"),
        FeeKind.OtherService => Words.Of("Another optional service"),
        _ => kind.ToString(),
    };
}

/// <summary>A fee's price from a month on.</summary>
public sealed record PriceRow(DateOnly StartsOn, decimal Amount, DateTimeOffset RecordedAtUtc, string RecordedByName);

/// <summary>A line of a centre's price list, with every price it has had.</summary>
public sealed record FeeRow(Guid Id, FeeKind Kind, string? Name, bool IsEachTime, DateOnly? LastMonth, IReadOnlyList<PriceRow> Prices)
{
    public string Title => Name ?? FeeKinds.Describe(Kind);

    public bool IsOfferedIn(DateOnly month) => LastMonth is null || month <= LastMonth;

    /// <summary>The price in force in a month: the latest that has started, the last recorded first.</summary>
    public PriceRow? PriceIn(DateOnly month) =>
        Prices.Where(p => p.StartsOn <= month).OrderByDescending(p => p.StartsOn).ThenByDescending(p => p.RecordedAtUtc).FirstOrDefault();

    /// <summary>The next price recorded to start after a month, if any.</summary>
    public PriceRow? PriceAfter(DateOnly month) =>
        Prices.Where(p => p.StartsOn > month).OrderBy(p => p.StartsOn).ThenByDescending(p => p.RecordedAtUtc).FirstOrDefault();
}

/// <summary>What a centre charges in a month, and the province's limits on it.</summary>
/// <param name="Rule">The province's limits, or null for a centre without its grant, which they don't bind.</param>
public sealed record PriceList(IReadOnlyList<FeeRow> Fees, ParentFeeRule? Rule)
{
    public FeeRow? Find(Guid id) => Fees.FirstOrDefault(f => f.Id == id);

    public decimal? LimitOf(FeeKind kind) => FeeKinds.LimitOf(kind, Rule);

    /// <summary>Whether the province has set its limits for a month. Later ones wait for its next agreement.</summary>
    public static bool IsKnown(ParentFeeRule rule, DateOnly month) => rule.EffectiveTo is not { } last || ClaimCalendar.LastDayOf(month) <= last;
}

/// <summary>A price to record: dollars, from a month.</summary>
public sealed record PriceInput(decimal? Amount, DateOnly? StartsOn);

/// <summary>A fee or optional service to add to the price list, with its first price.</summary>
public sealed record FeeInput(FeeKind? Kind, string? Name, bool IsEachTime, PriceInput Price);

/// <summary>What can go on a price list (Alberta plan, task 12).</summary>
public static class FeeRules
{
    /// <summary>
    /// Where a centre with the grant tells the ministry of an optional service it adds, changes or stops,
    /// "at least 30 days prior to making such changes" (the funding guide, June 2026).
    /// </summary>
    public const string GrantEmail = "ccaffordgrant@gov.ab.ca";

    /// <summary>
    /// The Canada Revenue Agency's GST/HST Memorandum 21-1, "Child Care Services" (December 2019), in the language
    /// shown now. Care of children 14 and under is exempt, and in its example 30 an optional catered lunch is taxable.
    /// </summary>
    public static string GstUrl => "https://www.canada.ca/" + (Dates.IsFrench
        ? "fr/agence-revenu/services/formulaires-publications/publications/21-1/services-garde-enfants.html"
        : "en/revenue-agency/services/forms-publications/publications/21-1/child-care-services.html");

    /// <summary>What is wrong with a price, in the form's order, or nothing.</summary>
    /// <param name="limit">The province's limit in the month the price starts, if there is one.</param>
    public static IReadOnlyList<string> CheckPrice(PriceInput input, decimal? limit, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (CheckAmount(input.Amount) is { } problem)
        {
            problems.Add(problem);
        }
        else if (limit is { } most && input.Amount > most)
        {
            problems.Add(Words.Of("The province's limit is {0} a month.", Money.Format(most)));
        }
        if (input.StartsOn is not { } startsOn || !BillingCalendar.MonthsToStart(today).Contains(startsOn))
        {
            problems.Add(Words.Of("Choose the month it starts."));
        }
        return problems;
    }

    /// <summary>What is wrong with an amount of money, or null.</summary>
    public static string? CheckAmount(decimal? amount) => amount switch
    {
        null or < 0 => Words.Of("Enter the amount."),
        > FeePrice.MaxAmount => Words.Of("Check the amount: it is over {0}.", Money.Format(FeePrice.MaxAmount)),
        { } typed when !Money.IsInCents(typed) => Words.Of("Enter the amount in dollars and cents."),
        _ => null,
    };

    /// <summary>What is wrong with a fee to add, in the form's order, or nothing.</summary>
    /// <param name="offered">The names already on the list and still offered.</param>
    public static IReadOnlyList<string> CheckFee(FeeInput input, IEnumerable<string> offered, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (input.Kind is not { } kind || FeeKinds.IsByHours(kind))
        {
            problems.Add(Words.Of("Choose what it is for."));
        }
        var name = input.Name?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            problems.Add(Words.Of("Enter a name for it, as families will read it."));
        }
        else if (name.Length > CentreFee.MaxNameLength)
        {
            problems.Add(Words.Of("The name can't be longer than {0} characters.", CentreFee.MaxNameLength));
        }
        else if (offered.Contains(name, StringComparer.CurrentCultureIgnoreCase))
        {
            problems.Add(Words.Of("{0} is on the price list already.", name));
        }
        // Neither the province's limits nor its grant touch what these two and the services cost.
        problems.AddRange(CheckPrice(input.Price, limit: null, today));
        return problems;
    }
}
