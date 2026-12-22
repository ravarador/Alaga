using System.Globalization;
using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;

namespace Alaga.Web.Billing;

/// <summary>What a one-time charge can be for.</summary>
public static class ChargeKinds
{
    /// <summary>The kinds that aren't a service of the price list, in the form's order: a credit last.</summary>
    public static readonly IReadOnlyList<ChargeKind> Others = [.. Enum.GetValues<ChargeKind>().Where(k => k != ChargeKind.Service)];

    public static string Describe(ChargeKind kind) => kind switch
    {
        ChargeKind.Service => Words.Of("Optional service"),
        ChargeKind.LatePickUp => Words.Of("Late pick-up"),
        ChargeKind.LatePayment => Words.Of("Late payment"),
        ChargeKind.InsufficientFunds => Words.Of("Returned payment (insufficient funds)"),
        ChargeKind.CreditCard => Words.Of("Credit card fee"),
        ChargeKind.Registration => Words.Of("Registration"),
        ChargeKind.Deposit => Words.Of("Deposit"),
        ChargeKind.Holding => Words.Of("Holding a space"),
        ChargeKind.Termination => Words.Of("Leaving without notice"),
        ChargeKind.Fundraising => Words.Of("Society or fundraising fee"),
        ChargeKind.Credit => Words.Of("Credit"),
        _ => kind.ToString(),
    };
}

/// <summary>A one-time charge or credit, as recorded.</summary>
/// <param name="Amount">Dollars, below zero for a credit.</param>
/// <param name="InvoiceNumber">The invoice it is on, once one was sent.</param>
public sealed record ChargeRow(
    Guid Id, Guid ChildId, ChargeKind Kind, Guid? FeeId, string? Note, DateOnly ChargedOn, decimal Amount, string? AgreedByName, DateOnly? AgreedOn,
    DateTimeOffset RecordedAtUtc, string RecordedByName, Guid? InvoiceId = null, int? InvoiceNumber = null)
{
    /// <summary>The line it makes on a bill.</summary>
    public BillLine Line(PriceList prices)
    {
        ArgumentNullException.ThrowIfNull(prices);
        var service = FeeId is { } id ? prices.Find(id) : null;
        return new BillLine(BillLineKind.Charge, Amount, service?.Kind, service?.Title, Charge: new OneTimeCharge(Id, Kind, Note, ChargedOn));
    }
}

/// <summary>A line of an invoice, and whose it is.</summary>
/// <param name="BilledFor">What it bills (<see cref="KeyOf"/>), or null on an invoice that was cancelled.</param>
public sealed record InvoiceLineRow(Guid ChildId, string ChildName, BillLine Line, string? BilledFor)
{
    /// <summary>
    /// What a line bills, for example a child's care in a month. No two invoices that stand have the same,
    /// so nothing is billed twice, by two people at once or in two tries (<see cref="InvoiceLine.BilledFor"/>).
    /// </summary>
    public static string KeyOf(BillLine line, Guid centreId, Guid childId, DateOnly month)
    {
        ArgumentNullException.ThrowIfNull(line);
        var of = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        return line.Kind switch
        {
            BillLineKind.Service => $"service:{line.ChoiceId:N}:{of}",
            BillLineKind.Charge => $"charge:{line.Charge!.Id:N}",
            // A child who moves in the middle of a month has care at two centres in it.
            _ => $"{line.Kind.ToString().ToLowerInvariant()}:{centreId:N}:{childId:N}:{of}",
        };
    }
}

/// <summary>An invoice Alaga would make now.</summary>
public sealed record InvoiceDraft(PayerRow Payer, IReadOnlyList<InvoiceLineRow> Lines)
{
    public decimal Total => Lines.Sum(l => l.Line.Amount);
}

/// <summary>A child with something to bill that can't go on an invoice yet, and why.</summary>
public sealed record UnbilledChild(Guid ChildId, string Name, IReadOnlyList<string> Problems);

/// <summary>An invoice as it was sent, or as it stands since.</summary>
public sealed record InvoiceRow(
    Guid Id, Guid CentreId, string CentreName, int Number, DateOnly Month, Guid PayerContactId, string PayerName, string? HowToPay, DateOnly IssuedOn, DateOnly DueOn,
    decimal Total, DateTimeOffset IssuedAtUtc, string IssuedByName, DateTimeOffset? EmailedAtUtc, string? EmailedTo,
    DateTimeOffset? CancelledAtUtc, string? CancelledByName, string? CancelReason, IReadOnlyList<InvoiceLineRow> Lines)
{
    public bool IsCancelled => CancelledAtUtc is not null;
}

/// <summary>
/// Works out the invoices of a month (Alberta plan, task 14): one for each person who pays, with the
/// month's bill of each of their children (<see cref="ChildBills"/>) and the one-time charges up to then,
/// less what an invoice that stands has already. So a service added after the invoice went out makes a
/// further one, and nothing is billed twice.
/// </summary>
public static class InvoiceDrafts
{
    /// <summary>The invoices to send, by who pays, and the children who can't be billed yet.</summary>
    /// <param name="bills">The month's bill of every child at the centre, and of any other with a charge.</param>
    /// <param name="charges">The one-time charges on no invoice yet.</param>
    /// <param name="billed">What the invoices that stand bill already (<see cref="InvoiceLineRow.KeyOf"/>).</param>
    public static (IReadOnlyList<InvoiceDraft> Drafts, IReadOnlyList<UnbilledChild> Unbilled) Make(
        Guid centreId, DateOnly month, IReadOnlyList<ChildBill> bills, IReadOnlyList<ChargeRow> charges, PriceList prices, IReadOnlySet<string> billed)
    {
        ArgumentNullException.ThrowIfNull(bills);
        ArgumentNullException.ThrowIfNull(billed);
        var last = ClaimCalendar.LastDayOf(month);
        var due = charges.Where(c => c.ChargedOn <= last).ToLookup(c => c.ChildId);
        var (lines, unbilled) = (new List<(PayerRow Payer, InvoiceLineRow Line)>(), new List<UnbilledChild>());
        foreach (var bill in bills)
        {
            InvoiceLineRow Row(BillLine line) => new(bill.ChildId, bill.Name, line, InvoiceLineRow.KeyOf(line, centreId, bill.ChildId, month));
            bool IsNew(InvoiceLineRow row) => !billed.Contains(row.BilledFor!);
            var theirs = due[bill.ChildId].OrderBy(c => c.ChargedOn).ThenBy(c => c.RecordedAtUtc).Select(c => Row(c.Line(prices))).Where(IsNew).ToList();
            if (bill is { WhyNoInvoice: { } why, IsHere: true })
            {
                if (theirs.Count > 0)
                {
                    unbilled.Add(new UnbilledChild(bill.ChildId, bill.Name, [Words.Of("There is a one-time charge for them, but no invoice goes out for them: {0}", why)]));
                }
                continue;
            }
            // Once the month's care is on an invoice, what has changed since is said beside that invoice.
            var careIsBilled = !IsNew(Row(new BillLine(BillLineKind.Care, 0)));
            if (bill.Problems.Count > 0 && !careIsBilled)
            {
                unbilled.Add(new UnbilledChild(bill.ChildId, bill.Name, bill.Problems));
                continue;
            }
            List<InvoiceLineRow> rows = [.. (bill.Problems.Count > 0 ? [] : bill.Lines).Select(Row).Where(IsNew), .. theirs];
            if (rows.Count == 0)
            {
                continue;
            }
            if (bill.Payer is not { } payer)
            {
                unbilled.Add(new UnbilledChild(bill.ChildId, bill.Name, [Words.Of("No parent or guardian on file to send it to.")]));
                continue;
            }
            lines.AddRange(rows.Select(r => (payer, r)));
        }
        return (
            [.. lines.GroupBy(l => l.Payer.ContactId).Select(g => new InvoiceDraft(g.First().Payer, [.. g.Select(l => l.Line)])).OrderBy(d => d.Payer.Name, StringComparer.CurrentCultureIgnoreCase)],
            unbilled);
    }

    /// <summary>
    /// What an invoice would come to if it were made now, or null when that is what it says. A one-time
    /// charge stays as it was. A child whose bill can't be told now isn't compared.
    /// </summary>
    public static decimal? TotalNow(InvoiceRow invoice, IReadOnlyList<ChildBill> bills)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (invoice.IsCancelled)
        {
            return null;
        }
        var byChild = bills.ToDictionary(b => b.ChildId);
        var now = 0m;
        foreach (var row in invoice.Lines)
        {
            if (row.Line.Kind == BillLineKind.Charge || !byChild.TryGetValue(row.ChildId, out var bill) || bill.Problems.Count > 0)
            {
                now += row.Line.Amount;
                continue;
            }
            now += bill.Lines.FirstOrDefault(l => InvoiceLineRow.KeyOf(l, invoice.CentreId, bill.ChildId, invoice.Month) == row.BilledFor)?.Amount ?? 0;
        }
        return now == invoice.Total ? null : now;
    }
}

/// <summary>What can be recorded about invoices and one-time charges (Alberta plan, task 14).</summary>
public static class InvoiceRules
{
    /// <summary>How long a family has when the month an invoice is for has already begun.</summary>
    private const int DaysToPay = 7;

    /// <summary>The furthest ahead an invoice can be due.</summary>
    private const int MostDaysToPay = 92;

    /// <summary>The day an invoice is due unless the centre says otherwise: the 1st of its month, or a week from now once that has passed.</summary>
    public static DateOnly DefaultDueOn(DateOnly month, DateOnly today) => month >= today ? month : today.AddDays(DaysToPay);

    /// <summary>What is wrong with a day to pay by, or null.</summary>
    public static string? CheckDueOn(DateOnly? dueOn, DateOnly today) =>
        dueOn is { } day && day >= today && day <= today.AddDays(MostDaysToPay)
            ? null
            : Words.Of("Choose a day to pay by, from today to {0}.", ClaimCalendar.Day(today.AddDays(MostDaysToPay)));
}

/// <summary>A child a one-time charge is for, and the parent who agreed to it when it is a service.</summary>
public sealed record ChargedChild(Guid ChildId, Guid? AgreedByContactId);

/// <summary>A one-time charge or credit to record, for one child or several.</summary>
/// <param name="Amount">Dollars, above zero for a credit too. A service has its price from the price list.</param>
public sealed record ChargeInput(ChargeKind? Kind, Guid? FeeId, DateOnly? On, decimal? Amount, string? Note, DateOnly? AgreedOn, IReadOnlyList<ChargedChild> Children);

/// <summary>A child a charge can be recorded for.</summary>
/// <param name="RoomName">Their room, or null when they have none.</param>
/// <param name="Guardians">Who can agree to a service: the parents and guardians on their record.</param>
/// <param name="Payer">Who their invoice goes to.</param>
public sealed record ChargeableChild(Guid Id, string Name, string? RoomName, IReadOnlyList<PayerRow> Guardians, PayerRow? Payer);

/// <summary>What can be recorded as a one-time charge (Alberta plan, task 14).</summary>
public static class ChargeRules
{
    /// <summary>How far from today the day of a charge can be.</summary>
    private const int MonthsAround = 3;

    public static DateOnly EarliestOn(DateOnly today) => today.AddMonths(-MonthsAround);

    public static DateOnly LatestOn(DateOnly today) => today.AddMonths(MonthsAround);

    /// <summary>What is wrong with a charge, in the form's order, or nothing.</summary>
    /// <param name="children">The children the centre can charge.</param>
    /// <param name="recorded">The charges on file, on an invoice or not.</param>
    public static IReadOnlyList<string> Check(
        ChargeInput input, IReadOnlyList<ChargeableChild> children, PriceList prices, IReadOnlyList<ChargeRow> recorded, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(prices);
        var problems = new List<string>();
        var on = input.On is { } day && day >= EarliestOn(today) && day <= LatestOn(today) ? day : (DateOnly?)null;
        if (input.Kind is not { } kind)
        {
            problems.Add(Words.Of("Choose what the charge is for."));
        }
        else if (kind == ChargeKind.Service)
        {
            var month = ClaimCalendar.MonthOf(on ?? today);
            if (input.FeeId is not { } feeId || prices.Find(feeId) is not { IsEachTime: true } fee || !fee.IsOfferedIn(month))
            {
                problems.Add(Words.Of("Choose the service."));
            }
            else if (fee.PriceIn(month) is not { Amount: > 0 })
            {
                problems.Add(Words.Of("No price for {0} in {1}.", fee.Title, ClaimCalendar.Name(month)));
            }
        }
        if (on is null)
        {
            problems.Add(Words.Of("Choose the day it is for, from {0} to {1}.", ClaimCalendar.Day(EarliestOn(today)), ClaimCalendar.Day(LatestOn(today))));
        }
        if (input.Kind is not (null or ChargeKind.Service))
        {
            if (input.Amount is 0)
            {
                problems.Add(Words.Of("Enter the amount."));
            }
            else if (FeeRules.CheckAmount(input.Amount) is { } problem)
            {
                problems.Add(problem);
            }
        }
        var note = input.Note?.Trim();
        if (input.Kind == ChargeKind.Credit && string.IsNullOrEmpty(note))
        {
            problems.Add(Words.Of("Enter what the credit is for, as the family will read it."));
        }
        else if (note?.Length > ChildCharge.MaxNoteLength)
        {
            problems.Add(Words.Of("Keep the note to {0} characters.", ChildCharge.MaxNoteLength));
        }
        if (input.Kind == ChargeKind.Service && (input.AgreedOn is not { } agreedOn || agreedOn > today))
        {
            problems.Add(Words.Of("Enter the day they agreed, today or earlier."));
        }
        if (input.Children.Count == 0)
        {
            problems.Add(Words.Of("Tick each child it is for."));
        }
        foreach (var chosen in input.Children)
        {
            if (children.FirstOrDefault(c => c.Id == chosen.ChildId) is not { } child)
            {
                problems.Add(Words.Of(ChildBillingService.ChildNotFound));
                continue;
            }
            if (input.Kind == ChargeKind.Service && child.Guardians.All(g => g.ContactId != chosen.AgreedByContactId))
            {
                problems.Add(Words.Of("Choose the parent or guardian who agreed for {0}.", child.Name));
            }
            // Two credits on one day can both be right; the same trip or the same late pick-up twice can't.
            if (input.Kind != ChargeKind.Credit && recorded.Any(c => c.ChildId == child.Id && c.Kind == input.Kind && c.FeeId == input.FeeId && c.ChargedOn == on))
            {
                problems.Add(Words.Of("{0} has this charge for that day already.", child.Name));
            }
        }
        return problems;
    }
}
