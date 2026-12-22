using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>What a parent was billed at a centre and paid it, as their own page shows it.</summary>
/// <param name="HowToPay">What the centre says now about how to pay.</param>
/// <param name="Invoices">Every one they were sent, the last first, those cancelled since included.</param>
public sealed record MyAccount(
    Guid CentreId, string CentreName, string? HowToPay, decimal Balance, IReadOnlyList<MyInvoice> Invoices, IReadOnlyList<PaymentRow> Payments)
{
    /// <summary>How much should have been paid by now.</summary>
    public decimal Overdue => Unpaid.Where(s => s.IsOverdue).Sum(s => s.Owed);

    private IEnumerable<InvoiceStanding> Unpaid => Invoices.Select(i => i.Standing).OfType<InvoiceStanding>().Where(s => s.Owed > 0);

    /// <summary>"You owe $652.50, $326.25 of it overdue since January 1, 2027."</summary>
    public string Text
    {
        get
        {
            if (Balance <= 0)
            {
                return Balance < 0 ? Words.Of("You have a credit of {0}. It goes towards your next invoice.", Money.Format(-Balance)) : Words.Of("You owe nothing.");
            }
            var owed = Money.Format(Balance);
            if (Overdue > 0)
            {
                var since = ClaimCalendar.Day(Unpaid.Where(s => s.IsOverdue).Min(s => s.DueOn));
                return Overdue >= Balance ? Words.Of("You owe {0}, overdue since {1}.", owed, since) : Words.Of("You owe {0}, {1} of it overdue since {2}.", owed, Money.Format(Overdue), since);
            }
            return Unpaid.Select(s => s.DueOn).Distinct().ToList() is [var day] ? Words.Of("You owe {0}, to pay by {1}.", owed, ClaimCalendar.Day(day)) : Words.Of("You owe {0}.", owed);
        }
    }
}

/// <summary>An invoice a parent was sent.</summary>
/// <param name="Standing">What was paid of it, or null when it is cancelled.</param>
public sealed record MyInvoice(InvoiceRow Invoice, InvoiceStanding? Standing);

/// <summary>
/// A parent's own invoices and payments (Alberta plan, task 16). They see what they pay for themselves:
/// invoices made out to the contact their account is linked to, in the organisation they are signed in to.
/// The other parent's stay with the other parent. Why an invoice was cancelled and who recorded a payment
/// are the centre's, so neither is here for a page to show.
/// </summary>
public sealed class FamilyInvoiceService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    /// <summary>Where a parent finds their invoices, under the app's address.</summary>
    public const string Path = "/app/family/invoices";

    /// <summary>The link to an invoice's PDF.</summary>
    public static string PdfUrl(Guid invoiceId) => $"{Path}/{invoiceId}.pdf";

    /// <summary>What the signed-in parent was billed and paid, a centre at a time. Empty when nobody billed them.</summary>
    public async Task<IReadOnlyList<MyAccount>> MineAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await MyContactIdsAsync(db, cancellationToken) is not { Count: > 0 } mine)
        {
            return [];
        }
        var invoices = await BillingData.InvoicesAsync(db.Invoices.Where(i => mine.Contains(i.PayerContactId)), cancellationToken);
        List<Guid> centreIds = [.. invoices.Select(i => i.CentreId)
            .Union(await db.FamilyPayments.Where(p => mine.Contains(p.PayerContactId) && p.TakenBackAtUtc == null).Select(p => p.CentreId).Distinct().ToListAsync(cancellationToken))];
        var centres = await db.Centres.AsNoTracking().Where(c => centreIds.Contains(c.Id)).OrderBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.TimeZoneId, c.HowToPay }).ToListAsync(cancellationToken);
        var accounts = new List<MyAccount>();
        foreach (var centre in centres)
        {
            var today = CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);
            var payments = await BillingData.PaymentsAsync(db, centre.Id, mine, cancellationToken);
            var paid = await BillingData.PaidAsync(db, centre.Id, mine, cancellationToken);
            List<InvoiceRow> theirs = [.. invoices.Where(i => i.CentreId == centre.Id).OrderByDescending(i => i.Number)];
            accounts.Add(new MyAccount(
                centre.Id, centre.Name, centre.HowToPay, theirs.Where(i => !i.IsCancelled).Sum(i => i.Total) - payments.Sum(p => p.Amount),
                [.. theirs.Select(i => new MyInvoice(i, i.IsCancelled ? null : new InvoiceStanding(i.Total, paid.GetValueOrDefault(i.Id), i.DueOn, today)))], payments));
        }
        return accounts;
    }

    /// <summary>One of the signed-in parent's invoices, or null when it isn't theirs.</summary>
    public async Task<MyInvoice?> InvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        (await MineAsync(cancellationToken)).SelectMany(a => a.Invoices).FirstOrDefault(i => i.Invoice.Id == invoiceId);

    /// <summary>An invoice of theirs as a PDF, or null when it isn't theirs.</summary>
    public async Task<InvoiceFile?> PdfAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        await InvoiceAsync(invoiceId, cancellationToken) is { Invoice: var invoice } ? new InvoiceFile(InvoicePdfMaker.Make([invoice]), $"invoice-{invoice.Number}.pdf") : null;

    /// <summary>The contacts of this organisation that are the signed-in parent.</summary>
    private async Task<IReadOnlyList<Guid>> MyContactIdsAsync(AlagaDbContext db, CancellationToken cancellationToken)
    {
        if (AlagaClaims.UserIdOf(currentUser.User) is not { } userId || !AlagaClaims.RolesOf(currentUser.User).Any(r => r.Role == Role.Parent))
        {
            return [];
        }
        return await db.Contacts.Where(c => c.UserId == userId).Select(c => c.Id).ToListAsync(cancellationToken);
    }
}
