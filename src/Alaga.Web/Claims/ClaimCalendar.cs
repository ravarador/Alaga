using System.Globalization;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;

namespace Alaga.Web.Claims;

/// <summary>
/// The days around Alberta's monthly claim (Alberta plan, task 11): one calendar month, typed into the
/// province's Child Care Licensing Portal after it ends. Alaga doesn't send it.
/// <para>
/// From alberta.ca, "Submit a monthly claim" (read Dec 22, 2026): a claim can be started from the 25th
/// and submitted "only on or after the 1st of the following month". From the Alberta Child Care
/// Affordability Grant Funding Guide (June 2026), "Monthly claim advance": the advance, about 80% of a
/// usual claim, needs "a claim for the previous month by the 20th calendar day".
/// </para>
/// <para>
/// The province gives two last days. Its page "Early Childhood Educator Workforce Supports Program"
/// (read Dec 22, 2026) says "within 60 days of the last calendar day of each month"; its Funding Guide
/// for Early Childhood Educator Workforce Supports (April 2026), "no later than three (3) months after
/// the end of each claim period". Alaga goes by the earlier one, and names the later once it has passed.
/// UNVERIFIED: which of the two the province holds a centre to.
/// </para>
/// </summary>
public static class ClaimCalendar
{
    /// <summary>The province's portal, where claims are typed in (linked from "Submit a monthly claim").</summary>
    public const string PortalUrl = "https://childcareoperators.alberta.ca/";

    /// <summary>The province's page about the claim, with its user guide.</summary>
    public const string ProvincePage = "https://www.alberta.ca/submit-a-monthly-claim";

    /// <summary>The Alberta Child Care Affordability Grant Funding Guide.</summary>
    public const string AffordabilityGuide = "https://open.alberta.ca/publications/alberta-child-care-affordability-grant-funding-guide";

    /// <summary>The Funding Guide for Early Childhood Educator Workforce Supports, which has the wage top-up.</summary>
    public const string WorkforceGuide = "https://open.alberta.ca/publications/funding-guide-for-early-childhood-educator-workforce-supports";

    /// <summary>The Child Care Claims Unit (both funding guides).</summary>
    public const string ClaimsUnitPhone = "1-855-638-6121";

    /// <summary>How many months back the worksheet offers, beside the one we are in.</summary>
    public const int MonthsBack = 12;

    /// <summary>Alberta is the one province whose claim Alaga knows.</summary>
    public static bool AppliesIn(string province) => province == Provinces.Alberta;

    /// <summary>The first day of a day's month.</summary>
    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    public static DateOnly LastDayOf(DateOnly month) => MonthOf(month).AddMonths(1).AddDays(-1);

    /// <summary>This month and the ones before it, newest first.</summary>
    public static IReadOnlyList<DateOnly> Months(DateOnly today) =>
        [.. Enumerable.Range(0, MonthsBack + 1).Select(ago => MonthOf(today).AddMonths(-ago))];

    /// <summary>The month to claim now: the last one that is over.</summary>
    public static DateOnly DefaultMonth(DateOnly today) => MonthOf(today).AddMonths(-1);

    /// <summary>The first day the portal takes a month's claim.</summary>
    public static DateOnly OpensOn(DateOnly month) => MonthOf(month).AddMonths(1);

    /// <summary>The last day that keeps the monthly advance coming.</summary>
    public static DateOnly AdvanceDay(DateOnly month) => MonthOf(month).AddMonths(1).AddDays(19);

    /// <summary>60 days after the month's last day.</summary>
    public static DateOnly LastDayToSend(DateOnly month) => LastDayOf(month).AddDays(60);

    /// <summary>Three months after the month: "April claim must be submitted no later than July 31".</summary>
    public static DateOnly GuideLastDay(DateOnly month) => MonthOf(month).AddMonths(4).AddDays(-1);

    /// <summary>
    /// The last day to ask for an adjustment: "within three (3) months following the month in which the
    /// original claim was submitted" (the April 2026 guide, "Claiming wage top-up").
    /// </summary>
    public static DateOnly AdjustBy(DateOnly sentOn) => MonthOf(sentOn).AddMonths(4).AddDays(-1);

    /// <summary>"November 2026".</summary>
    public static string Name(DateOnly month) => Dates.Format(month, "MMMM yyyy");

    public static string Day(DateOnly day) => Dates.Format(day, "MMMM d, yyyy");

    /// <summary>"7.50 h", as the timesheets' file writes hours: the same in both languages, to be typed as it is.</summary>
    public static string Hours(int minutes) => $"{DecimalHours(minutes)} h";

    /// <summary>"151.25", or "151,25" in French.</summary>
    public static string DecimalHours(int minutes) => (minutes / 60m).ToString("0.00", Dates.IsFrench ? Dates.French : CultureInfo.InvariantCulture);

    /// <summary>What is left to do about a month nobody has marked as sent.</summary>
    public static string Due(DateOnly month, DateOnly today)
    {
        if (today < OpensOn(month))
        {
            return Words.Of("{0} isn't over yet, so these hours will still change. You can send the claim from {1}.", Name(month), Day(OpensOn(month)));
        }
        if (today <= AdvanceDay(month))
        {
            return Words.Of("Send it by {0} to keep the monthly advance.", Day(AdvanceDay(month)));
        }
        if (today <= LastDayToSend(month))
        {
            return Words.Of("The last day to send it is {0}.", Day(LastDayToSend(month)));
        }
        return today <= GuideLastDay(month)
            ? Words.Of("The 60 days to send it ended on {0}. The province's funding guide allows until {1}: phone the Child Care Claims Unit at {2}.",
                Day(LastDayToSend(month)), Day(GuideLastDay(month)), ClaimsUnitPhone)
            : Words.Of("The time to send it ended on {0}.", Day(GuideLastDay(month)));
    }

    /// <summary>The months a centre may still be reminded of: over, and not past the later of the two last days. Oldest first.</summary>
    public static IReadOnlyList<DateOnly> ToRemindOf(DateOnly today) =>
        [.. Enumerable.Range(1, 4).Select(ago => MonthOf(today).AddMonths(-ago)).Where(m => today <= GuideLastDay(m)).Order()];
}
