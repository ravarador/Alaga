using Alaga.Data.Entities;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;

namespace Alaga.Web.Billing;

/// <summary>How a family can pay.</summary>
public static class PaymentMethods
{
    /// <summary>In the form's order.</summary>
    public static readonly IReadOnlyList<PaymentMethod> All = Enum.GetValues<PaymentMethod>();

    public static string Describe(PaymentMethod method) => method switch
    {
        PaymentMethod.ETransfer => Words.Of("E-transfer"),
        PaymentMethod.Cheque => Words.Of("Cheque"),
        PaymentMethod.Cash => Words.Of("Cash"),
        PaymentMethod.DirectDeposit => Words.Of("Direct deposit"),
        PaymentMethod.Card => Words.Of("Debit or credit card"),
        PaymentMethod.Other => Words.Of("Another way"),
        _ => method.ToString(),
    };
}

/// <summary>A payment as recorded, or money given back.</summary>
/// <param name="Amount">Dollars, below zero for money given back.</param>
public sealed record PaymentRow(
    Guid Id, Guid PayerContactId, DateOnly PaidOn, PaymentMethod Method, decimal Amount, string? Reference, DateTimeOffset RecordedAtUtc, string RecordedByName)
{
    /// <summary>"$326.25 from Ana Santos, January 2, 2027" or "$50.00 given back to Ana Santos, January 9, 2027".</summary>
    public string Text(string name) => Amount < 0
        ? Words.Of("{0} given back to {1}, {2}", Money.Format(-Amount), name, ClaimCalendar.Day(PaidOn))
        : Words.Of("{0} from {1}, {2}", Money.Format(Amount), name, ClaimCalendar.Day(PaidOn));

    /// <summary>"E-transfer, CA3x7".</summary>
    public string How => Reference is null ? PaymentMethods.Describe(Method) : Words.Of("{0}, {1}", PaymentMethods.Describe(Method), Reference);
}

/// <summary>What an invoice asks for, as payments are set against it.</summary>
public sealed record BilledAmount(Guid InvoiceId, int Number, DateOnly DueOn, decimal Total);

/// <summary>How the invoices of one person stand after what they paid.</summary>
/// <param name="Paid">How much of each invoice is settled, by its id. Below zero for a credit that went to their other invoices.</param>
/// <param name="Balance">What they still owe in all. Below zero is a credit.</param>
public sealed record Settlement(IReadOnlyDictionary<Guid, decimal> Paid, decimal Balance);

/// <summary>How an invoice stands.</summary>
/// <param name="Paid">How much of it is settled (<see cref="Settlement.Paid"/>).</param>
/// <param name="Today">Today at the centre.</param>
public sealed record InvoiceStanding(decimal Total, decimal Paid, DateOnly DueOn, DateOnly Today)
{
    /// <summary>What is left to pay, or below zero what is left of a credit.</summary>
    public decimal Owed => Total - Paid;

    public bool IsOverdue => Owed > 0 && DueOn < Today;

    /// <summary>"Paid", "$126.25 left, by January 1, 2027", "$326.25 overdue since January 1, 2027".</summary>
    public string Text => this switch
    {
        { Total: < 0, Owed: < 0 } => Words.Of("Credit, {0} left", Money.Format(-Owed)),
        { Total: < 0 } => Words.Of("Credit, all used"),
        { Total: 0 } => Words.Of("Nothing to pay"),
        { Owed: 0 } => Words.Of("[invoice] Paid"),
        { IsOverdue: true } => Words.Of("{0} overdue since {1}", Money.Format(Owed), ClaimCalendar.Day(DueOn)),
        { Paid: 0 } => Words.Of("Pay by {0}", ClaimCalendar.Day(DueOn)),
        _ => Words.Of("{0} left, by {1}", Money.Format(Owed), ClaimCalendar.Day(DueOn)),
    };
}

/// <summary>What one person was billed at a centre and paid it.</summary>
/// <param name="Children">The names of the children they pay for.</param>
/// <param name="Balance">What they owe. Below zero is a credit.</param>
/// <param name="Overdue">How much of it should have been paid by now.</param>
/// <param name="OverdueSince">The day to pay by of the oldest invoice that is late.</param>
public sealed record FamilyAccount(Guid ContactId, string Name, IReadOnlyList<string> Children, decimal Balance, decimal Overdue, DateOnly? OverdueSince)
{
    /// <summary>What can be given back to them.</summary>
    public decimal Credit => Math.Max(0, -Balance);

    /// <summary>"Ana Santos (Maya Santos, Leo Santos)".</summary>
    public string Label => Children.Count == 0 ? Name : $"{Name} ({string.Join(", ", Children)})";

    /// <summary>"Ana Santos owes $652.50, $326.25 of it overdue since January 1, 2027."</summary>
    public string Text => this switch
    {
        { Balance: < 0 } => Words.Of("{0} has a credit of {1}.", Name, Money.Format(Credit)),
        { Balance: 0 } => Words.Of("{0} owes nothing.", Name),
        { OverdueSince: null } => Words.Of("{0} owes {1}.", Name, Money.Format(Balance)),
        { OverdueSince: { } since } when Overdue >= Balance => Words.Of("{0} owes {1}, overdue since {2}.", Name, Money.Format(Balance), ClaimCalendar.Day(since)),
        { OverdueSince: { } since } => Words.Of("{0} owes {1}, {2} of it overdue since {3}.", Name, Money.Format(Balance), Money.Format(Overdue), ClaimCalendar.Day(since)),
    };

    /// <summary>A person's account, from their invoices that stand and how those are settled.</summary>
    public static FamilyAccount Make(
        Guid contactId, string name, IReadOnlyList<string> children, IReadOnlyCollection<BilledAmount> invoices, Settlement settlement, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(settlement);
        var late = invoices.Where(i => i.DueOn < today && i.Total > settlement.Paid[i.InvoiceId]).ToList();
        return new FamilyAccount(
            contactId, name, children, settlement.Balance, late.Sum(i => i.Total - settlement.Paid[i.InvoiceId]), late.Count == 0 ? null : late.Min(i => i.DueOn));
    }
}

/// <summary>What the families of a centre owe it in all. One family's credit isn't set against what another owes.</summary>
/// <param name="Overdue">How much of it should have been paid by now.</param>
public sealed record CentreBalance(decimal Owed, decimal Overdue)
{
    public static CentreBalance Of(IEnumerable<FamilyAccount> accounts)
    {
        List<FamilyAccount> owing = [.. accounts.Where(a => a.Balance > 0)];
        return new CentreBalance(owing.Sum(a => a.Balance), owing.Sum(a => a.Overdue));
    }

    /// <summary>"$842.50 owed, $516.25 of it overdue".</summary>
    public string Text => this switch
    {
        { Owed: 0 } => Words.Of("Nothing owed"),
        { Overdue: 0 } => Words.Of("{0} owed", Money.Format(Owed)),
        _ when Overdue >= Owed => Words.Of("{0} overdue", Money.Format(Owed)),
        _ => Words.Of("{0} owed, {1} of it overdue", Money.Format(Owed), Money.Format(Overdue)),
    };
}

/// <summary>
/// Sets what a person paid against their invoices at a centre (Alberta plan, task 15). The oldest invoice is
/// paid first, by the day to pay it by, and credit invoices are used up before money is. What is left over
/// is a credit, which goes to their next invoice by itself.
/// </summary>
public static class Accounts
{
    /// <param name="invoices">Their invoices that stand: a cancelled one asks for nothing, and what was paid for it goes to the others.</param>
    /// <param name="payments">What they paid, less what was given back.</param>
    public static Settlement Settle(IReadOnlyCollection<BilledAmount> invoices, decimal payments)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        List<BilledAmount> oldestFirst = [.. invoices.OrderBy(i => i.DueOn).ThenBy(i => i.Number)];
        var credits = -oldestFirst.Where(i => i.Total < 0).Sum(i => i.Total);
        var (creditLeft, moneyLeft) = (credits, Math.Max(0, payments));
        var paid = new Dictionary<Guid, decimal>();
        foreach (var invoice in oldestFirst.Where(i => i.Total >= 0))
        {
            var fromCredit = Math.Min(creditLeft, invoice.Total);
            var fromMoney = Math.Min(moneyLeft, invoice.Total - fromCredit);
            (creditLeft, moneyLeft) = (creditLeft - fromCredit, moneyLeft - fromMoney);
            paid[invoice.InvoiceId] = fromCredit + fromMoney;
        }
        var used = credits - creditLeft;
        foreach (var credit in oldestFirst.Where(i => i.Total < 0))
        {
            var part = Math.Min(used, -credit.Total);
            used -= part;
            paid[credit.InvoiceId] = -part;
        }
        return new Settlement(paid, oldestFirst.Sum(i => i.Total) - payments);
    }

    /// <summary>
    /// How much was collected for each child of an invoice of which <paramref name="paid"/> is settled: child
    /// by child, in the invoice's order. A child with more taken off than charged pays part of the others'.
    /// </summary>
    public static IReadOnlyDictionary<Guid, decimal> PaidByChild(IEnumerable<InvoiceLineRow> lines, decimal paid)
    {
        List<(Guid Id, decimal Total)> children = [.. lines.GroupBy(l => l.ChildId).Select(g => (g.Key, g.Sum(l => l.Line.Amount)))];
        var total = children.Sum(c => c.Total);
        if (paid == total)
        {
            return children.ToDictionary(c => c.Id, c => c.Total);
        }
        // What comes off counts in full, except on an invoice that is a credit and was used in part.
        var isCredit = total < 0;
        var left = isCredit ? -paid + children.Where(c => c.Total > 0).Sum(c => c.Total) : paid - children.Where(c => c.Total < 0).Sum(c => c.Total);
        var byChild = new Dictionary<Guid, decimal>();
        foreach (var (id, charged) in children)
        {
            if (isCredit ? charged >= 0 : charged <= 0)
            {
                byChild[id] = charged;
                continue;
            }
            var part = Math.Min(left, Math.Abs(charged));
            left -= part;
            byChild[id] = isCredit ? -part : part;
        }
        return byChild;
    }
}

/// <summary>A payment to record, or money given back.</summary>
/// <param name="Amount">Dollars, above zero for both.</param>
public sealed record PaymentInput(Guid? PayerContactId, bool IsGivenBack, decimal? Amount, DateOnly? PaidOn, PaymentMethod? Method, string? Reference);

/// <summary>What can be recorded as a payment (Alberta plan, task 15).</summary>
public static class PaymentRules
{
    /// <summary>How far back a payment can be recorded.</summary>
    private const int MonthsBack = 12;

    public static DateOnly EarliestOn(DateOnly today) => today.AddMonths(-MonthsBack);

    /// <summary>What is wrong with a payment, in the form's order, or nothing.</summary>
    /// <param name="account">Whose it is, or null when nobody the centre bills was chosen.</param>
    public static IReadOnlyList<string> Check(PaymentInput input, FamilyAccount? account, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        var problems = new List<string>();
        if (account is null)
        {
            problems.Add(Words.Of("Choose who paid."));
        }
        switch (input.Amount)
        {
            case null or <= 0:
                problems.Add(Words.Of("Enter the amount."));
                break;
            case > FamilyPayment.MaxAmount:
                problems.Add(Words.Of("Check the amount: it is over {0}.", Money.Format(FamilyPayment.MaxAmount)));
                break;
            case { } amount when !Money.IsInCents(amount):
                problems.Add(Words.Of("Enter the amount in dollars and cents."));
                break;
            case { } amount when input.IsGivenBack && account is { } theirs && amount > theirs.Credit:
                problems.Add(theirs.Credit > 0
                    ? Words.Of("They have a credit of {0}, so no more than that can be given back.", Money.Format(theirs.Credit))
                    : Words.Of("They have no credit to give back. Cancel an invoice, or add a credit under One-time charges, first."));
                break;
        }
        if (input.PaidOn is not { } day || day > today || day < EarliestOn(today))
        {
            problems.Add(Words.Of("Choose the day, from {0} to today.", ClaimCalendar.Day(EarliestOn(today))));
        }
        if (input.Method is null)
        {
            problems.Add(Words.Of("Choose how it was paid."));
        }
        if (input.Reference?.Trim().Length > FamilyPayment.MaxReferenceLength)
        {
            problems.Add(Words.Of("Keep the reference to {0} characters.", FamilyPayment.MaxReferenceLength));
        }
        return problems;
    }
}
