using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>A centre's one-time charges, as their page shows them.</summary>
/// <param name="Services">The services on the price list charged each time and offered in the month of the day asked for.</param>
/// <param name="Children">Who can be charged, by room, then by name.</param>
/// <param name="Names">The name of every child with a charge.</param>
/// <param name="Charges">Those on no invoice yet, and those of the last months that are on one.</param>
public sealed record ChargesSheet(
    Guid CentreId, string CentreName, DateOnly Today, PriceList Prices, IReadOnlyList<FeeRow> Services, IReadOnlyList<ChargeableChild> Children,
    IReadOnlyDictionary<Guid, string> Names, IReadOnlyList<ChargeRow> Charges);

/// <summary>
/// The charges and credits at an Alberta centre that aren't by the month (Alberta plan, task 14): a field
/// trip, a late pick-up, a deposit, an amount given back. Each goes on the next invoice of whoever pays for
/// the child. A service needs a parent who agreed to it, as the province's grant asks. The centre's owner,
/// director and billing admins (<see cref="BillingAccess"/>) record them, and each lands in the audit log.
/// </summary>
public sealed class ChargeService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string ChargeNotFound = "That charge wasn't found, or is on an invoice already.";

    /// <summary>The centres whose charges the person may open, by name.</summary>
    public async Task<IReadOnlyList<BillingCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await BillingData.CentresAsync(db, currentUser, cancellationToken)).Select(c => new BillingCentre(c.Id, c.Name))];
    }

    /// <summary>The charges of a centre, with the children and services for a new one, or null when it isn't the person's to open.</summary>
    /// <param name="on">The day a new charge is for: it decides the services' prices and which children are there. Today when null.</param>
    public async Task<ChargesSheet?> SheetAsync(Guid centreId, DateOnly? on, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is { } centre
            ? await SheetAsync(db, centre, on, cancellationToken)
            : null;
    }

    /// <summary>Records a charge or a credit for each child named. Nothing when saved; otherwise what is wrong, and nothing is saved.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(Guid centreId, ChargeInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var sheet = await SheetAsync(db, centre, input.On, cancellationToken);
        if (ChargeRules.Check(input, sheet.Children, sheet.Prices, sheet.Charges, sheet.Today) is { Count: > 0 } problems)
        {
            return problems;
        }
        var (kind, on, note) = (input.Kind!.Value, input.On!.Value, input.Note?.Trim());
        var amount = kind switch
        {
            ChargeKind.Service => sheet.Prices.Find(input.FeeId!.Value)!.PriceIn(ClaimCalendar.MonthOf(on))!.Amount,
            ChargeKind.Credit => -input.Amount!.Value,
            _ => input.Amount!.Value,
        };
        var isService = kind == ChargeKind.Service;
        foreach (var chosen in input.Children)
        {
            var agreedBy = isService ? sheet.Children.First(c => c.Id == chosen.ChildId).Guardians.First(g => g.ContactId == chosen.AgreedByContactId).Name : null;
            db.ChildCharges.Add(new ChildCharge
            {
                Id = Guid.NewGuid(),
                OrganisationId = centre.OrganisationId,
                CentreId = centreId,
                ChildId = chosen.ChildId,
                Kind = kind,
                FeeId = isService ? input.FeeId : null,
                Note = string.IsNullOrEmpty(note) ? null : note,
                ChargedOn = on,
                Amount = amount,
                AgreedByName = agreedBy,
                AgreedOn = isService ? input.AgreedOn : null,
                RecordedAtUtc = time.GetUtcNow(),
                RecordedByName = BillingData.NameOf(currentUser, ChildCharge.MaxRecordedByLength),
            });
        }
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes back a charge that is on no invoice. Null when done; otherwise what is wrong.</summary>
    public async Task<string?> TakeBackAsync(Guid centreId, Guid chargeId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is null
            || await db.ChildCharges.SingleOrDefaultAsync(
                c => c.Id == chargeId && c.CentreId == centreId && c.TakenBackAtUtc == null && !db.InvoiceLines.Any(l => l.ChargeId == c.Id && l.BilledFor != null),
                cancellationToken) is not { } charge)
        {
            return Words.Of(ChargeNotFound);
        }
        (charge.TakenBackAtUtc, charge.TakenBackByName) = (time.GetUtcNow(), BillingData.NameOf(currentUser, ChildCharge.MaxRecordedByLength));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (Exception e) when (SqlErrors.NumberOf(e) is 51000 or 1205)
        {
            // Taken back, or put on an invoice, by somebody else a moment ago. 1205 is SQL Server choosing
            // this save as a deadlock's victim, when the other one is still at it.
            return Words.Of(ChargeNotFound);
        }
    }

    private async Task<ChargesSheet> SheetAsync(AlagaDbContext db, BillingCentreRow centre, DateOnly? on, CancellationToken cancellationToken)
    {
        var today = CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);
        // A day far off is refused when the charge is recorded; until then the page shows today's children.
        var day = on is { } asked && asked >= ChargeRules.EarliestOn(today) && asked <= ChargeRules.LatestOn(today) ? asked : today;
        var month = ClaimCalendar.MonthOf(day);
        var prices = await BillingData.PricesAsync(db, centre, month, cancellationToken);
        var charges = await BillingData.ChargesAsync(db, centre.Id, ClaimCalendar.MonthOf(ChargeRules.EarliestOn(today)), childId: null, cancellationToken);

        // Beside those at the centre that month, whoever is still to start can owe a deposit.
        var starting = await db.Children.AsNoTracking().Where(c => c.CentreId == centre.Id && c.StartDate > day).Select(c => c.Id).ToListAsync(cancellationToken);
        var children = await BillingData.ChildrenAsync(db, centre.Id, month, childId: null, cancellationToken, starting);
        List<Guid> ids = [.. children.Select(c => c.Id)];
        var contacts = await BillingData.ContactsAsync(db, ids, cancellationToken);
        var rooms = await db.Children.AsNoTracking().Where(c => ids.Contains(c.Id) && c.RoomId != null)
            .Select(c => new { c.Id, c.Room!.Name })
            .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        List<Guid> charged = [.. charges.Select(c => c.ChildId).Distinct()];
        var names = await db.Children.AsNoTracking().Where(c => charged.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.FirstName + " " + c.LastName, cancellationToken);
        return new ChargesSheet(
            centre.Id, centre.Name, today, prices, [.. prices.Fees.Where(f => f.IsEachTime && f.IsOfferedIn(month))],
            [.. children.Select(c => new ChargeableChild(c.Id, c.Name, rooms.GetValueOrDefault(c.Id), [.. BillingData.ToChooseFrom(contacts.GetValueOrDefault(c.Id), c.Payer, currentUser, centre.Id).Where(p => p.IsGuardian)], c.Payer))
                .OrderBy(c => c.RoomName is null).ThenBy(c => c.RoomName, StringComparer.CurrentCultureIgnoreCase).ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)],
            names, charges);
    }
}
