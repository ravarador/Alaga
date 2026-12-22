using System.Globalization;
using System.Text;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Schedule;

namespace Alaga.Web.Billing;

/// <summary>What the record has of a child beside their fees.</summary>
/// <param name="Guardians">Each parent and guardian: "Ana Santos, 403-555-0101, ana@example.test".</param>
public sealed record FeeRecordChild(DateOnly DateOfBirth, IReadOnlyList<string> Guardians);

/// <summary>A child's fees in a month: what was charged for them, and how much of it was collected.</summary>
/// <param name="ExpectedMinutes">What their usual week makes of the month, where the hours decide the fee.</param>
/// <param name="Fee">The care fee, as the invoice has it.</param>
/// <param name="Services">Optional services, by the month and each time.</param>
/// <param name="Other">Every other one-time charge, less credits.</param>
/// <param name="Province">What the province paid of the care fee, below zero.</param>
/// <param name="Note">Why they were charged nothing, or an amount of their own.</param>
public sealed record FeeRecordRow(
    DateOnly Month, string ChildName, FeeRecordChild Child, int? ExpectedMinutes, string? Fee, decimal Care, decimal Services, decimal Other, decimal Province,
    decimal Collected, IReadOnlyList<string> Payers, IReadOnlyList<int> Invoices, string? Note)
{
    /// <summary>What the family was charged.</summary>
    public decimal Charged => Care + Services + Other + Province;
}

/// <summary>A CSV file of the record, and what to call it.</summary>
public sealed record FeeRecordFile(string Csv, string FileName);

/// <summary>
/// The record of parent fees an Alberta centre keeps (Alberta plan, task 15). From the Alberta Child Care
/// Affordability Grant Funding Guide (June 2026), "Record keeping and retention": claims records for each
/// child must include the child's name and birthdate, "Parent(s) name, phone number and email address",
/// "Hours the child is expected to attend", and "Parent fee charged/collected per child per month, including
/// any supplemental fees", for "six years following termination of the agreement". Daily attendance, the
/// one thing left on its list, is on the monthly claim (<see cref="ClaimService"/>).
/// </summary>
public static class FeeRecords
{
    /// <summary>The most months in one file.</summary>
    public const int MostMonths = 12;

    /// <summary>Whether a file can have the months from one to another.</summary>
    public static bool CanDownload(DateOnly from, DateOnly to) => from <= to && to < from.AddMonths(MostMonths);

    /// <summary>A child's line for a month.</summary>
    /// <param name="bill">Their bill as Alaga works it out now, for the hours and why there is no invoice.</param>
    /// <param name="reason">Why the centre bills them differently, as recorded.</param>
    /// <param name="invoices">The month's invoices that stand.</param>
    /// <param name="paid">How much of each is settled (<see cref="Settlement.Paid"/>).</param>
    public static FeeRecordRow Row(
        DateOnly month, ChildBill bill, string? reason, FeeRecordChild child, IReadOnlyList<InvoiceRow> invoices, IReadOnlyDictionary<Guid, decimal> paid)
    {
        ArgumentNullException.ThrowIfNull(bill);
        ArgumentNullException.ThrowIfNull(paid);
        List<InvoiceRow> theirs = [.. invoices.Where(i => i.Lines.Any(l => l.ChildId == bill.ChildId)).OrderBy(i => i.Number)];
        List<BillLine> lines = [.. theirs.SelectMany(i => i.Lines).Where(l => l.ChildId == bill.ChildId).Select(l => l.Line)];
        decimal Sum(Func<BillLine, bool> which) => lines.Where(which).Sum(l => l.Amount);
        static bool IsService(BillLine line) => line.Kind == BillLineKind.Service || line.Charge?.Kind == ChargeKind.Service;
        return new FeeRecordRow(
            month, bill.Name, child, bill.UsualMinutes, lines.FirstOrDefault(l => l.Kind == BillLineKind.Care)?.Text,
            Sum(l => l.Kind == BillLineKind.Care), Sum(IsService), Sum(l => l.Kind == BillLineKind.Charge && !IsService(l)),
            Sum(l => l.Kind is BillLineKind.Grant or BillLineKind.Subsidy),
            theirs.Sum(i => Accounts.PaidByChild(i.Lines, paid.GetValueOrDefault(i.Id))[bill.ChildId]),
            [.. theirs.Select(i => i.PayerName).Distinct()], [.. theirs.Select(i => i.Number)],
            bill.WhyNoInvoice ?? reason ?? (lines.Exists(l => l.Kind == BillLineKind.Care) ? null : Words.Of("Not billed yet")));
    }

    /// <summary>The record as CSV, a row per month and child, as UTF-8 text with amounts in dollars and hours as decimals.</summary>
    public static string Csv(IEnumerable<FeeRecordRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var text = new StringBuilder();
        text.AppendJoin(',', new[]
        {
            Words.Of("Month"), Words.Of("Child"), Words.Of("Date of birth"), Words.Of("Parents and guardians"), Words.Of("Hours expected"), Words.Of("Fee"),
            Words.Of("Care fee"), Words.Of("Optional services"), Words.Of("Other charges and credits"), Words.Of("Paid by the province"),
            Words.Of("Charged to the family"), Words.Of("Collected from the family"), Words.Of("Who pays"), Words.Of("Invoices"), Words.Of("Note"),
        }.Select(TimesheetRules.Cell)).Append("\r\n");
        foreach (var row in rows)
        {
            text.AppendJoin(',',
                BillingCalendar.Text(row.Month),
                TimesheetRules.Cell(row.ChildName),
                row.Child.DateOfBirth.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                TimesheetRules.Cell(string.Join("; ", row.Child.Guardians)),
                row.ExpectedMinutes is { } minutes ? (minutes / 60m).ToString("0.00", CultureInfo.InvariantCulture) : "",
                TimesheetRules.Cell(row.Fee ?? ""),
                Money.Field(row.Care), Money.Field(row.Services), Money.Field(row.Other), Money.Field(row.Province), Money.Field(row.Charged), Money.Field(row.Collected),
                TimesheetRules.Cell(string.Join("; ", row.Payers)),
                TimesheetRules.Cell(string.Join("; ", row.Invoices.Select(n => n.ToString(CultureInfo.InvariantCulture)))),
                TimesheetRules.Cell(row.Note ?? "")).Append("\r\n");
        }
        return text.ToString();
    }

    /// <summary>"fees-prairie-rose-2026-04-to-2027-03.csv".</summary>
    public static string FileName(string centreName, DateOnly from, DateOnly to) =>
        $"fees-{TimesheetRules.InFileName(centreName)}{BillingCalendar.Text(from)}-to-{BillingCalendar.Text(to)}.csv";
}
