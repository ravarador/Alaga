using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Email;
using Alaga.Web.Identity;
using Alaga.Web.Localization;
using Alaga.Web.Push;
using Alaga.Web.Reports;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>A month's invoices at a centre: those to send, and those that were.</summary>
/// <param name="DueOn">The day to pay by that the page starts with.</param>
/// <param name="LimitsEndOn">The last day the province has set its limits for, when the month is after it.</param>
public sealed record InvoicingMonth(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly Month, DateOnly Today, DateOnly DueOn, string? HowToPay, DateOnly? LimitsEndOn,
    IReadOnlyList<InvoiceDraft> Drafts, IReadOnlyList<UnbilledChild> Unbilled, IReadOnlyList<SentInvoice> Sent);

/// <summary>An invoice that was sent.</summary>
/// <param name="TotalNow">What it would come to if it were made now, when that is something else.</param>
/// <param name="EmailNow">Where an email to whoever pays would go today.</param>
/// <param name="Standing">What was paid of it, or null when it is cancelled.</param>
public sealed record SentInvoice(InvoiceRow Invoice, string TimeZoneId, decimal? TotalNow, string? EmailNow, InvoiceStanding? Standing);

/// <summary>An invoice to send, with the total the person saw, so that nobody sends another amount than they read.</summary>
public sealed record InvoiceToSend(Guid PayerContactId, decimal Total);

/// <summary>What came of sending.</summary>
/// <param name="NoEmail">Who has no email on file, so the centre gives them their invoice on paper.</param>
public sealed record SendResult(int Sent, int Emailed, IReadOnlyList<string> NoEmail, IReadOnlyList<string> Problems);

/// <summary>
/// An Alberta centre's monthly invoices (Alberta plan, task 14). What is still to send is worked out each
/// time (<see cref="InvoiceDrafts"/>); an invoice is stored when it is sent, with a number of the centre's
/// own, and stays as it was. A wrong one is cancelled, which makes what it billed due again. The centre's
/// owner, director and billing admins (<see cref="BillingAccess"/>) send and cancel them, and each lands in
/// the audit log.
/// </summary>
public sealed class InvoiceService(
    IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, IEmailSender email, IConfiguration configuration, TimeProvider time,
    ILogger<InvoiceService> logger, FamilyPushQueue? toFamilies = null)
{
    public const string InvoiceNotFound = "That invoice wasn't found, or was already cancelled.";

    /// <summary>How often an invoice is tried again when somebody else sends one at the same moment.</summary>
    private const int MostTries = 5;

    /// <summary>The centres whose invoices the person may open, by name.</summary>
    public async Task<IReadOnlyList<BillingCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await BillingData.CentresAsync(db, currentUser, cancellationToken)).Select(c => new BillingCentre(c.Id, c.Name))];
    }

    /// <summary>Today at a centre, or null when its billing isn't the person's to open.</summary>
    public async Task<DateOnly?> TodayAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is { } centre ? TodayAt(centre) : null;
    }

    /// <summary>A month's invoices, or null when the centre isn't the person's to open.</summary>
    public async Task<InvoicingMonth?> MonthAsync(Guid centreId, DateOnly month, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        month = ClaimCalendar.MonthOf(month);
        var today = TodayAt(centre);
        var work = await WorkAsync(db, centre, month, cancellationToken);
        var paid = await BillingData.PaidAsync(db, centre.Id, [.. work.Invoices.Select(i => i.PayerContactId).Distinct()], cancellationToken);
        return new InvoicingMonth(
            centre.Id, centre.Name, centre.TimeZoneId, month, today, InvoiceRules.DefaultDueOn(month, today), centre.HowToPay,
            work.Prices.Rule is { } rule && !PriceList.IsKnown(rule, month) ? rule.EffectiveTo : null, work.Drafts, work.Unbilled,
            [.. work.Invoices.Select(i => new SentInvoice(i, centre.TimeZoneId, InvoiceDrafts.TotalNow(i, work.Bills), null, StandingOf(i, paid, today)))]);
    }

    /// <summary>One invoice, or null when it isn't the person's to open.</summary>
    public async Task<SentInvoice?> InvoiceAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if ((await BillingData.InvoicesAsync(db.Invoices.Where(i => i.Id == invoiceId), cancellationToken)).SingleOrDefault() is not { } invoice
            || await BillingData.CentreAsync(db, currentUser, invoice.CentreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var work = invoice.IsCancelled ? null : await WorkAsync(db, centre, invoice.Month, cancellationToken);
        var paid = await BillingData.PaidAsync(db, centre.Id, [invoice.PayerContactId], cancellationToken);
        return new SentInvoice(invoice, centre.TimeZoneId, work is null ? null : InvoiceDrafts.TotalNow(invoice, work.Bills),
            (await PayerAsync(db, invoice.PayerContactId, cancellationToken)).Email, StandingOf(invoice, paid, TodayAt(centre)));
    }

    private static InvoiceStanding? StandingOf(InvoiceRow invoice, IReadOnlyDictionary<Guid, decimal> paid, DateOnly today) =>
        paid.TryGetValue(invoice.Id, out var part) ? new InvoiceStanding(invoice.Total, part, invoice.DueOn, today) : null;

    /// <summary>
    /// Makes the invoices of the people named, as they were shown, then emails each. One whose amount has
    /// changed since is left for the person to look at again.
    /// </summary>
    public async Task<SendResult> SendAsync(
        Guid centreId, DateOnly month, DateOnly? dueOn, IReadOnlyList<InvoiceToSend> shown, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(shown);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return new SendResult(0, 0, [], [Words.Of(BillingAccess.CentreNotFound)]);
        }
        month = ClaimCalendar.MonthOf(month);
        var today = TodayAt(centre);
        if (InvoiceRules.CheckDueOn(dueOn, today) is { } wrongDay)
        {
            return new SendResult(0, 0, [], [wrongDay]);
        }
        var problems = new List<string>();
        var sent = new List<(Invoice Invoice, PayerRow Payer)>();
        var work = await WorkAsync(db, centre, month, cancellationToken);
        var number = await NextNumberAsync(db, centreId, cancellationToken);
        var gone = 0;
        foreach (var wanted in shown)
        {
            for (var tries = 1; ; tries++)
            {
                if (work.Drafts.FirstOrDefault(d => d.Payer.ContactId == wanted.PayerContactId) is not { } draft)
                {
                    gone++;
                    break;
                }
                if (draft.Total != wanted.Total)
                {
                    problems.Add(Words.Of("{0}'s invoice wasn't sent: it has changed from {1} to {2} since you opened this page. Look at it again.",
                        draft.Payer.Name, Money.Format(wanted.Total), Money.Format(draft.Total)));
                    break;
                }
                var invoice = Make(centre, month, today, dueOn!.Value, number, draft);
                db.Invoices.Add(invoice);
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (Exception e) when (SqlErrors.NumberOf(e) is 2601 or 2627 or 51000 or 1205 && tries < MostTries)
                {
                    // At the same moment somebody else took the number, billed the same, or took a charge back (1205 when
                    // the two saves waited for each other): look again.
                    db.ChangeTracker.Clear();
                    work = await WorkAsync(db, centre, month, cancellationToken);
                    number = await NextNumberAsync(db, centreId, cancellationToken);
                    continue;
                }
                sent.Add((invoice, draft.Payer));
                number++;
                break;
            }
        }

        if (gone > 0)
        {
            problems.Add(gone == 1
                ? Words.Of("An invoice had nothing left on it: somebody else may have sent it a moment ago.")
                : Words.Of("{0} invoices had nothing left on them: somebody else may have sent them a moment ago.", gone));
        }

        // Every invoice is stored by now, so an email that fails, or a page that is closed, loses none.
        foreach (var (invoice, _) in sent)
        {
            Notify(invoice, () => Words.Of("Your invoice for {0} is here", ClaimCalendar.Name(invoice.Month)));
        }
        var emailed = 0;
        foreach (var (invoice, payer) in sent.Where(s => s.Payer.Email is not null))
        {
            if (db.Entry(invoice).State == EntityState.Detached)
            {
                // Forgotten when a later one had to be tried again.
                db.Attach(invoice);
            }
            var (problem, goOn) = await EmailAsync(db, invoice, (payer.Name, payer.Email, payer.Language, payer.HasAccount), cancellationToken);
            if (problem is null)
            {
                emailed++;
                continue;
            }
            problems.Add(problem);
            if (!goOn)
            {
                break;
            }
        }
        return new SendResult(sent.Count, emailed, [.. sent.Where(s => s.Payer.Email is null).Select(s => s.Payer.Name)], problems);
    }

    /// <summary>Emails an invoice once more, to the address on file now. Null when it went; otherwise what is wrong.</summary>
    public async Task<string?> EmailAgainAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await FindAsync(db, invoiceId, cancellationToken) is not { } invoice)
        {
            return Words.Of(InvoiceNotFound);
        }
        var payer = await PayerAsync(db, invoice.PayerContactId, cancellationToken);
        return payer.Email is null
            ? Words.Of("{0} has no email on file.", payer.Name)
            : (await EmailAsync(db, invoice, payer, cancellationToken)).Problem;
    }

    /// <summary>
    /// Cancels an invoice, so that what it billed can go on a new one. A family that was emailed it is told
    /// by email. Nothing when it is done; otherwise what is wrong, though the invoice may be cancelled.
    /// </summary>
    public async Task<string?> CancelAsync(Guid invoiceId, string? reason, CancellationToken cancellationToken = default)
    {
        reason = reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return Words.Of("Enter why it is cancelled.");
        }
        if (reason.Length > Invoice.MaxReasonLength)
        {
            return Words.Of("Keep the reason to {0} characters.", Invoice.MaxReasonLength);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await FindAsync(db, invoiceId, cancellationToken) is not { } invoice)
        {
            return Words.Of(InvoiceNotFound);
        }
        (invoice.CancelledAtUtc, invoice.CancelledByName, invoice.CancelReason) = (time.GetUtcNow(), BillingData.NameOf(currentUser, Invoice.MaxNameLength), reason);
        foreach (var line in invoice.Lines)
        {
            line.BilledFor = null;
        }
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception e) when (SqlErrors.NumberOf(e) is 51000 or 1205)
        {
            // Cancelled by somebody else a moment ago.
            return Words.Of(InvoiceNotFound);
        }
        Notify(invoice, () => InvoiceEmails.CancelledSubject(BillingData.RowOf(invoice)));
        if (invoice.EmailedAtUtc is null || await PayerAsync(db, invoice.PayerContactId, cancellationToken) is not { Email: { } to } payer)
        {
            return null;
        }
        try
        {
            await email.SendAsync(Languages.In(payer.Language, () => InvoiceEmails.Cancelled(BillingData.RowOf(invoice), to)), cancellationToken);
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The email that invoice {InvoiceId} is cancelled didn't go out", invoiceId);
            return Words.Of("The invoice is cancelled, but the email that says so didn't go out: {0}", WhyNotSent(e));
        }
    }

    /// <summary>Records what every invoice says below the total from now on. Null when saved; otherwise what is wrong.</summary>
    public async Task<string?> SetHowToPayAsync(Guid centreId, string? howToPay, CancellationToken cancellationToken = default)
    {
        howToPay = howToPay?.Trim();
        if (howToPay?.Length > Centre.MaxHowToPayLength)
        {
            return Words.Of("Keep it to {0} characters.", Centre.MaxHowToPayLength);
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is null)
        {
            return Words.Of(BillingAccess.CentreNotFound);
        }
        var centre = await db.Centres.SingleAsync(c => c.Id == centreId, cancellationToken);
        centre.HowToPay = string.IsNullOrEmpty(howToPay) ? null : howToPay;
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    /// <summary>An invoice's PDF, or null when it isn't the person's to open.</summary>
    public async Task<InvoiceFile?> PdfAsync(Guid invoiceId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return (await BillingData.InvoicesAsync(db.Invoices.Where(i => i.Id == invoiceId), cancellationToken)).SingleOrDefault() is { } invoice
            && await BillingData.CentreAsync(db, currentUser, invoice.CentreId, cancellationToken) is not null
                ? new InvoiceFile(InvoicePdfMaker.Make([invoice]), $"invoice-{invoice.Number}.pdf")
                : null;
    }

    /// <summary>The PDF of a month's invoices that went to nobody by email, to print; null when there is none.</summary>
    public async Task<InvoiceFile?> PdfToPrintAsync(Guid centreId, DateOnly month, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is null)
        {
            return null;
        }
        month = ClaimCalendar.MonthOf(month);
        var invoices = await BillingData.InvoicesAsync(
            db.Invoices.Where(i => i.CentreId == centreId && i.Month == month && i.CancelledAtUtc == null && i.EmailedAtUtc == null), cancellationToken);
        return invoices.Count == 0 ? null : new InvoiceFile(InvoicePdfMaker.Make(invoices), $"invoices-{BillingCalendar.Text(month)}.pdf");
    }

    private DateOnly TodayAt(BillingCentreRow centre) => CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);

    /// <summary>What a month's invoices are worked out from, and what there is to send.</summary>
    private sealed record Work(
        PriceList Prices, IReadOnlyList<InvoiceRow> Invoices, IReadOnlyList<ChildBill> Bills, IReadOnlyList<InvoiceDraft> Drafts, IReadOnlyList<UnbilledChild> Unbilled);

    private static async Task<Work> WorkAsync(AlagaDbContext db, BillingCentreRow centre, DateOnly month, CancellationToken cancellationToken)
    {
        var prices = await BillingData.PricesAsync(db, centre, month, cancellationToken);
        var charges = await BillingData.ChargesAsync(db, centre.Id, from: null, childId: null, cancellationToken);
        var invoices = await BillingData.InvoicesAsync(db.Invoices.Where(i => i.CentreId == centre.Id && i.Month == month), cancellationToken);
        var last = ClaimCalendar.LastDayOf(month);
        // Someone who isn't here that month can still have a charge to pay, or be on an invoice sent before they left.
        List<Guid> also = [.. charges.Where(c => c.ChargedOn <= last).Select(c => c.ChildId).Union(invoices.Where(i => !i.IsCancelled).SelectMany(i => i.Lines).Select(l => l.ChildId))];
        var children = await BillingData.ChildrenAsync(db, centre.Id, month, childId: null, cancellationToken, also);
        List<ChildBill> bills = [.. children.Select(c => ChildBills.Make(c, prices, month))];
        var (drafts, unbilled) = InvoiceDrafts.Make(
            centre.Id, month, bills, charges, prices, invoices.SelectMany(i => i.Lines).Select(l => l.BilledFor).OfType<string>().ToHashSet());
        return new Work(prices, invoices, bills, drafts, unbilled);
    }

    private static async Task<int> NextNumberAsync(AlagaDbContext db, Guid centreId, CancellationToken cancellationToken) =>
        (await db.Invoices.Where(i => i.CentreId == centreId).MaxAsync(i => (int?)i.Number, cancellationToken) ?? 0) + 1;

    private Invoice Make(BillingCentreRow centre, DateOnly month, DateOnly today, DateOnly dueOn, int number, InvoiceDraft draft)
    {
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centre.Id,
            Number = number,
            Month = month,
            PayerContactId = draft.Payer.ContactId,
            PayerName = draft.Payer.Name,
            CentreName = centre.Name,
            HowToPay = centre.HowToPay,
            IssuedOn = today,
            DueOn = dueOn,
            Total = draft.Total,
            IssuedAtUtc = time.GetUtcNow(),
            IssuedByName = BillingData.NameOf(currentUser, Invoice.MaxNameLength),
        };
        invoice.Lines.AddRange(draft.Lines.Select((row, i) => new InvoiceLine
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            InvoiceId = invoice.Id,
            Position = i + 1,
            ChildId = row.ChildId,
            ChildName = row.ChildName,
            Kind = row.Line.Kind,
            Fee = row.Line.Fee,
            Charge = row.Line.Charge?.Kind,
            Name = row.Line.Name,
            Note = row.Line.Charge?.Note,
            ChargedOn = row.Line.Charge?.On,
            Amount = row.Line.Amount,
            ChargeId = row.Line.Charge?.Id,
            BilledFor = row.BilledFor,
        }));
        return invoice;
    }

    /// <summary>An invoice that stands, to change, when it is the person's to open.</summary>
    private async Task<Invoice?> FindAsync(AlagaDbContext db, Guid invoiceId, CancellationToken cancellationToken) =>
        await db.Invoices.Include(i => i.Lines).SingleOrDefaultAsync(i => i.Id == invoiceId && i.CancelledAtUtc == null, cancellationToken) is { } invoice
        && await BillingData.CentreAsync(db, currentUser, invoice.CentreId, cancellationToken) is not null
            ? invoice
            : null;

    /// <summary>Shows it on the phone of whoever pays, if they get notifications: never the amount, which others could read there.</summary>
    private void Notify(Invoice invoice, Func<string> text) =>
        toFamilies?.Enqueue(FamilyPush.For(invoice.OrganisationId, FamilyNews.Invoice, invoice.PayerContactId, () =>
            new FamilyNote(invoice.CentreName, text(), FamilyInvoiceService.Path, $"invoice-{invoice.Id:N}")));

    /// <summary>Whoever pays, with the address and the language on file now.</summary>
    private static async Task<(string Name, string? Email, string? Language, bool HasAccount)> PayerAsync(AlagaDbContext db, Guid contactId, CancellationToken cancellationToken)
    {
        var payer = await db.Contacts.AsNoTracking().Where(c => c.Id == contactId)
            .Select(c => new { c.FullName, c.Email, AccountEmail = c.User!.Email, c.User!.Language, c.UserId })
            .SingleAsync(cancellationToken);
        return (payer.FullName, payer.AccountEmail ?? payer.Email, payer.Language, payer.UserId is not null);
    }

    /// <summary>Emails an invoice and records that it went. Otherwise says why not, and whether the next one is worth trying.</summary>
    private async Task<(string? Problem, bool GoOn)> EmailAsync(
        AlagaDbContext db, Invoice invoice, (string Name, string? Email, string? Language, bool HasAccount) payer, CancellationToken cancellationToken)
    {
        var to = payer.Email!;
        var link = payer.HasAccount && configuration[ScheduledReportSender.PublicBaseUrlSetting] is { Length: > 0 } address
            ? address.TrimEnd('/') + FamilyInvoiceService.Path
            : null;
        try
        {
            await email.SendAsync(Languages.In(payer.Language, () => InvoiceEmails.Sent(BillingData.RowOf(invoice), to, payer.HasAccount, link)), cancellationToken);
        }
        catch (EmailNotConfiguredException e)
        {
            return (Words.Of(e.Message), false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogWarning(e, "The email of invoice {InvoiceId} didn't go out", invoice.Id);
            return (Words.Of("The email to {0} didn't go out: {1}", to, WhyNotSent(e)), true);
        }
        (invoice.EmailedAtUtc, invoice.EmailedTo) = (time.GetUtcNow(), to);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (null, true);
        }
        catch (Exception e) when (SqlErrors.NumberOf(e) is 51000 or 1205)
        {
            // Whoever cancelled it saw no email to take back.
            db.ChangeTracker.Clear();
            return (Words.Of("Invoice {0} was cancelled while it was being emailed. Tell {1}.", invoice.Number, payer.Name), true);
        }
    }

    private static string WhyNotSent(Exception e) => e is EmailNotSentException ? Words.Of(e.Message) : Words.Of("The address or the mail server refused it.");
}

/// <summary>A PDF of invoices, and what to call it.</summary>
public sealed record InvoiceFile(byte[] Content, string FileName);
