using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>What families owe a centre, and what they paid it lately.</summary>
/// <param name="Accounts">Everybody the centre bills or billed: those who are late first, then those who owe, then the others.</param>
/// <param name="Lately">The payments recorded last, the last one first.</param>
/// <param name="FirstMonth">The month of the centre's first invoice, or null while it has none.</param>
/// <param name="LastMonth">The month of its last one.</param>
/// <param name="CanOpenRecord">Whether the person may download the record of fees (<see cref="PaymentService.FeeRecordAsync"/>).</param>
public sealed record PaymentsSheet(
    Guid CentreId, string CentreName, DateOnly Today, IReadOnlyList<FamilyAccount> Accounts, IReadOnlyList<PaymentRow> Lately,
    DateOnly? FirstMonth, DateOnly? LastMonth, bool CanOpenRecord)
{
    public string NameOf(PaymentRow payment) => Accounts.FirstOrDefault(a => a.ContactId == payment.PayerContactId)?.Name ?? "";
}

/// <summary>One person's account at a centre: every invoice that stands, the last first, and every payment.</summary>
public sealed record AccountSheet(
    Guid CentreId, string CentreName, DateOnly Today, FamilyAccount Account, string? Email, IReadOnlyList<AccountInvoice> Invoices, IReadOnlyList<PaymentRow> Payments);

/// <summary>An invoice on somebody's account.</summary>
public sealed record AccountInvoice(Guid Id, int Number, DateOnly Month, InvoiceStanding Standing);

/// <summary>
/// What families paid an Alberta centre, and what they still owe (Alberta plan, task 15). Somebody at the
/// centre records each payment by hand, from its bank account or its cash box: Alaga takes none itself. It is
/// set against the family's invoices, the oldest first (<see cref="Accounts"/>). The centre's owner, director
/// and billing admins (<see cref="BillingAccess"/>) record them, and each lands in the audit log.
/// </summary>
public sealed class PaymentService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string PaymentNotFound = "That payment wasn't found, or was already removed.";

    /// <summary>How many of the last payments the page shows.</summary>
    private const int Latest = 20;

    /// <summary>The centres whose payments the person may open, by name.</summary>
    public async Task<IReadOnlyList<BillingCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await BillingData.CentresAsync(db, currentUser, cancellationToken)).Select(c => new BillingCentre(c.Id, c.Name))];
    }

    /// <summary>What the families of a centre owe, or null when it isn't the person's to open.</summary>
    public async Task<PaymentsSheet?> SheetAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var today = TodayAt(centre);
        var payments = await BillingData.PaymentsAsync(db, centreId, payerIds: null, cancellationToken);
        var accounts = await AccountsAsync(db, centre, today, contactId: null, payments, cancellationToken);
        var months = db.Invoices.Where(i => i.CentreId == centreId && i.CancelledAtUtc == null).Select(i => (DateOnly?)i.Month);
        return new PaymentsSheet(
            centre.Id, centre.Name, today,
            [.. accounts.OrderBy(a => a.OverdueSince ?? DateOnly.MaxValue).ThenByDescending(a => a.Balance > 0).ThenByDescending(a => a.Balance < 0)
                .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)],
            [.. payments.OrderByDescending(p => p.RecordedAtUtc).Take(Latest)],
            await months.MinAsync(cancellationToken), await months.MaxAsync(cancellationToken), ClaimAccess.CanOpen(currentUser.User, centreId));
    }

    /// <summary>One person's account at a centre, or null when the centre isn't the person's to open or bills nobody of that id.</summary>
    public async Task<AccountSheet?> AccountAsync(Guid centreId, Guid contactId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var today = TodayAt(centre);
        var payments = await BillingData.PaymentsAsync(db, centreId, [contactId], cancellationToken);
        if ((await AccountsAsync(db, centre, today, contactId, payments, cancellationToken)).SingleOrDefault() is not { } account)
        {
            return null;
        }
        var paid = await BillingData.PaidAsync(db, centreId, [contactId], cancellationToken);
        var invoices = await db.Invoices.AsNoTracking()
            .Where(i => i.CentreId == centreId && i.PayerContactId == contactId && i.CancelledAtUtc == null)
            .OrderByDescending(i => i.Number)
            .Select(i => new { i.Id, i.Number, i.Month, i.Total, i.DueOn })
            .ToListAsync(cancellationToken);
        var email = await db.Contacts.AsNoTracking().Where(c => c.Id == contactId).Select(c => c.User!.Email ?? c.Email).SingleAsync(cancellationToken);
        return new AccountSheet(
            centre.Id, centre.Name, today, account, email,
            [.. invoices.Select(i => new AccountInvoice(i.Id, i.Number, i.Month, new InvoiceStanding(i.Total, paid.GetValueOrDefault(i.Id), i.DueOn, today)))], payments);
    }

    /// <summary>Records a payment, or money given back. Nothing when saved; otherwise what is wrong, and nothing is saved.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(Guid centreId, PaymentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var today = TodayAt(centre);
        var account = input.PayerContactId is { } payer
            ? (await AccountsAsync(db, centre, today, payer, await BillingData.PaymentsAsync(db, centreId, [payer], cancellationToken), cancellationToken)).SingleOrDefault()
            : null;
        if (PaymentRules.Check(input, account, today) is { Count: > 0 } problems)
        {
            return problems;
        }
        var reference = input.Reference?.Trim();
        db.FamilyPayments.Add(new FamilyPayment
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            PayerContactId = account!.ContactId,
            PaidOn = input.PaidOn!.Value,
            Method = input.Method!.Value,
            Amount = input.IsGivenBack ? -input.Amount!.Value : input.Amount!.Value,
            Reference = string.IsNullOrEmpty(reference) ? null : reference,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = BillingData.NameOf(currentUser, FamilyPayment.MaxRecordedByLength),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return [];
        }
        catch (DbUpdateException e) when (SqlErrors.NumberOf(e) is 2601 or 2627)
        {
            // The same one is on file, perhaps recorded by somebody else a moment ago (IX_FamilyPayments_Once).
            return [Words.Of("The same payment is on file already. If this is another one, give it a reference of its own.")];
        }
    }

    /// <summary>Takes back a payment recorded by mistake. Null when done; otherwise what is wrong.</summary>
    public async Task<string?> TakeBackAsync(Guid centreId, Guid paymentId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is null
            || await db.FamilyPayments.SingleOrDefaultAsync(p => p.Id == paymentId && p.CentreId == centreId && p.TakenBackAtUtc == null, cancellationToken) is not { } payment)
        {
            return Words.Of(PaymentNotFound);
        }
        (payment.TakenBackAtUtc, payment.TakenBackByName) = (time.GetUtcNow(), BillingData.NameOf(currentUser, FamilyPayment.MaxRecordedByLength));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (Exception e) when (SqlErrors.NumberOf(e) is 51000 or 1205)
        {
            // Taken back by somebody else a moment ago.
            return Words.Of(PaymentNotFound);
        }
    }

    /// <summary>
    /// The record of fees charged and collected for each child in each month from one to another, which the
    /// province asks a centre with its grant to keep (<see cref="FeeRecords"/>); or null when the months or
    /// the centre can't be opened. It has each child's birth date and parents, so it is for those who may
    /// open the monthly claim, not for billing admins.
    /// </summary>
    public async Task<FeeRecordFile?> FeeRecordAsync(Guid centreId, DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (!FeeRecords.CanDownload(from, to) || !ClaimAccess.CanOpen(currentUser.User, centreId)
            || await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var invoices = await BillingData.InvoicesAsync(
            db.Invoices.Where(i => i.CentreId == centreId && i.CancelledAtUtc == null && i.Month >= from && i.Month <= to), cancellationToken);
        var paid = await BillingData.PaidAsync(db, centreId, [.. invoices.Select(i => i.PayerContactId).Distinct()], cancellationToken);
        var today = TodayAt(centre);
        var rows = new List<FeeRecordRow>();
        for (var month = from; month <= to; month = month.AddMonths(1))
        {
            List<InvoiceRow> ofMonth = [.. invoices.Where(i => i.Month == month)];
            List<Guid> billed = [.. ofMonth.SelectMany(i => i.Lines).Select(l => l.ChildId).Distinct()];
            var children = await BillingData.ChildrenAsync(db, centreId, month, childId: null, cancellationToken, billed);
            var prices = await BillingData.PricesAsync(db, centre, month, cancellationToken);
            var people = await PeopleAsync(db, [.. children.Select(c => c.Id)], cancellationToken);
            rows.AddRange(children
                // A child who starts later isn't on this month's record unless something was charged for them.
                .Where(c => billed.Contains(c.Id) || (c.IsHere && month <= ClaimCalendar.MonthOf(today)))
                .Select(c => FeeRecords.Row(month, ChildBills.Make(c, prices, month), c.Billing?.Reason, people[c.Id], ofMonth, paid)));
        }
        return new FeeRecordFile(FeeRecords.Csv(rows), FeeRecords.FileName(centre.Name, from, to));
    }

    private DateOnly TodayAt(BillingCentreRow centre) => CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);

    /// <summary>
    /// Everybody a centre can have a payment from: those it billed, those who paid it, and those who pay for a
    /// child there now or soon, since a first payment can come before a first invoice.
    /// </summary>
    /// <param name="contactId">This person's account only, if they have one, or everybody's when null.</param>
    /// <param name="payments">What they paid.</param>
    private static async Task<IReadOnlyList<FamilyAccount>> AccountsAsync(
        AlagaDbContext db, BillingCentreRow centre, DateOnly today, Guid? contactId, IReadOnlyList<PaymentRow> payments, CancellationToken cancellationToken)
    {
        var billed = await BillingData.BilledAsync(db, centre.Id, contactId is { } one ? [one] : null, cancellationToken);
        var starting = await db.Children.AsNoTracking().Where(c => c.CentreId == centre.Id && c.StartDate > today).Select(c => c.Id).ToListAsync(cancellationToken);
        var paidFor = (await BillingData.ChildrenAsync(db, centre.Id, ClaimCalendar.MonthOf(today), childId: null, cancellationToken, starting))
            .Where(c => c.Payer is not null).Select(c => (c.Payer!.ContactId, ChildId: c.Id)).ToList();
        var onInvoices = await db.InvoiceLines.AsNoTracking()
            .Join(db.Invoices.Where(i => i.CentreId == centre.Id && i.CancelledAtUtc == null), l => l.InvoiceId, i => i.Id, (l, i) => new { i.PayerContactId, l.ChildId })
            .Distinct().ToListAsync(cancellationToken);
        var childrenOf = onInvoices.Select(l => (ContactId: l.PayerContactId, l.ChildId)).Concat(paidFor).Distinct().ToLookup(p => p.ContactId, p => p.ChildId);
        var paid = payments.ToLookup(p => p.PayerContactId, p => p.Amount);

        List<Guid> contactIds = [.. billed.Select(b => b.Key).Concat(paid.Select(p => p.Key)).Concat(childrenOf.Select(c => c.Key)).Distinct()
            .Where(id => contactId is null || id == contactId)];
        var names = await db.Contacts.AsNoTracking().Where(c => contactIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FullName, cancellationToken);
        List<Guid> childIds = [.. childrenOf.SelectMany(c => c).Distinct()];
        var children = await db.Children.AsNoTracking().Where(c => childIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
        return [.. contactIds.Select(id => FamilyAccount.Make(
            id, names[id], [.. childrenOf[id].Select(c => children[c]).Order(StringComparer.CurrentCultureIgnoreCase)],
            [.. billed[id]], Accounts.Settle([.. billed[id]], paid[id].Sum()), today))];
    }

    /// <summary>Each child's birth date, and their parents and guardians as the province's record has them.</summary>
    private static async Task<IReadOnlyDictionary<Guid, FeeRecordChild>> PeopleAsync(AlagaDbContext db, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken)
    {
        var guardians = (await db.ChildContacts.AsNoTracking()
                .Where(l => childIds.Contains(l.ChildId) && l.IsGuardian)
                .Select(l => new { l.ChildId, l.Contact.FullName, l.Contact.Phone, Email = l.Contact.User!.Email ?? l.Contact.Email })
                .ToListAsync(cancellationToken))
            .OrderBy(l => l.FullName, StringComparer.CurrentCultureIgnoreCase)
            .ToLookup(l => l.ChildId, l => string.Join(", ", new[] { l.FullName, l.Phone, l.Email }.Where(p => !string.IsNullOrWhiteSpace(p))));
        return (await db.Children.AsNoTracking().Where(c => childIds.Contains(c.Id)).Select(c => new { c.Id, c.DateOfBirth }).ToListAsync(cancellationToken))
            .ToDictionary(c => c.Id, c => new FeeRecordChild(c.DateOfBirth, [.. guardians[c.Id]]));
    }
}
