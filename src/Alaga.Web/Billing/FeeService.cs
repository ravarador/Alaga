using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>A centre's price list, as its page shows it.</summary>
/// <param name="ProvinceRule">The province's limits now, whether or not they bind this centre.</param>
public sealed record CentrePrices(Guid CentreId, string CentreName, DateOnly Today, bool HasGrant, PriceList List, ParentFeeRule? ProvinceRule);

/// <summary>
/// An Alberta centre's price list (Alberta plan, task 12): what a month of care costs, within the limits
/// of the province's grant, and the optional services a family can choose. Its owner, director and billing
/// admins (<see cref="BillingAccess"/>) see and change it. A price starts with a month and is never edited,
/// so an earlier month keeps the one it had. Each change lands in the audit log.
/// </summary>
public sealed class FeeService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string FeeNotFound = "That fee wasn't found on the price list.";

    /// <summary>The centres whose fees the person may open, by name.</summary>
    public async Task<IReadOnlyList<BillingCentre>> CentresAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        return [.. (await BillingData.CentresAsync(db, currentUser, cancellationToken)).Select(c => new BillingCentre(c.Id, c.Name))];
    }

    /// <summary>A centre's price list, or null when it isn't the person's to open.</summary>
    public async Task<CentrePrices?> PricesAsync(Guid centreId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        var today = CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);
        var month = ClaimCalendar.MonthOf(today);
        return new CentrePrices(centre.Id, centre.Name, today, !centre.HasNoGrant,
            await BillingData.PricesAsync(db, centre, month, cancellationToken), await BillingData.RuleAsync(db, centre.Province, month, cancellationToken));
    }

    /// <summary>
    /// Records the price of one of daycare's three fees from a month, adding the fee to the list the first
    /// time. Nothing when saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> RecordHourlyFeeAsync(Guid centreId, FeeKind kind, PriceInput input, CancellationToken cancellationToken = default)
    {
        if (!FeeKinds.IsByHours(kind))
        {
            return [Words.Of(FeeNotFound)];
        }
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var existing = await db.CentreFees.Where(f => f.CentreId == centreId && f.Kind == kind).Select(f => (Guid?)f.Id).SingleOrDefaultAsync(cancellationToken);
        return await RecordAsync(db, centre, kind, existing, null, input, cancellationToken);
    }

    /// <summary>Records a new price for a fee already on the list, from a month. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordPriceAsync(Guid centreId, Guid feeId, PriceInput input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        return await db.CentreFees.Where(f => f.Id == feeId && f.CentreId == centreId).Select(f => (FeeKind?)f.Kind).SingleOrDefaultAsync(cancellationToken) is { } kind
            ? await RecordAsync(db, centre, kind, feeId, null, input, cancellationToken)
            : [Words.Of(FeeNotFound)];
    }

    /// <summary>Adds a fee or an optional service to the list, with its first price. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> AddAsync(Guid centreId, FeeInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var today = CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);
        var month = ClaimCalendar.MonthOf(today);
        var names = await db.CentreFees.Where(f => f.CentreId == centreId && f.Name != null && (f.LastMonth == null || f.LastMonth >= month)).Select(f => f.Name!).ToListAsync(cancellationToken);
        var problems = FeeRules.CheckFee(input, names, today);
        return problems.Count > 0 ? problems : await RecordAsync(db, centre, input.Kind!.Value, null, input, input.Price, cancellationToken);
    }

    /// <summary>
    /// Stops offering a fee or a service after a month, or offers it again with no last month. Nothing when
    /// saved; otherwise what is wrong.
    /// </summary>
    public async Task<IReadOnlyList<string>> SetLastMonthAsync(Guid centreId, Guid feeId, DateOnly? lastMonth, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre
            || await db.CentreFees.SingleOrDefaultAsync(f => f.Id == feeId && f.CentreId == centreId, cancellationToken) is not { } fee
            || FeeKinds.IsByHours(fee.Kind))
        {
            return [Words.Of(FeeNotFound)];
        }
        if (lastMonth is { } last && !BillingCalendar.MonthsToStart(CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId)).Contains(last))
        {
            return [Words.Of("Choose the last month it is charged.")];
        }
        fee.LastMonth = lastMonth;
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Records whether a centre has the province's grant, and so its limits on what parents pay.</summary>
    public async Task SetGrantAsync(Guid centreId, bool hasGrant, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is null)
        {
            return;
        }
        var centre = await db.Centres.SingleAsync(c => c.Id == centreId, cancellationToken);
        centre.HasNoGrant = !hasGrant;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<string>> RecordAsync(
        AlagaDbContext db, BillingCentreRow centre, FeeKind kind, Guid? feeId, FeeInput? added, PriceInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var now = time.GetUtcNow();
        var rule = input.StartsOn is { } startsOn && !centre.HasNoGrant ? await BillingData.RuleAsync(db, centre.Province, startsOn, cancellationToken) : null;
        var problems = FeeRules.CheckPrice(input, FeeKinds.LimitOf(kind, rule), CentreTime.DayAt(now, centre.TimeZoneId));
        if (problems.Count > 0)
        {
            return problems;
        }
        if (feeId is null)
        {
            var fee = new CentreFee
            {
                Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, CentreId = centre.Id, Kind = kind, Name = added?.Name!.Trim(),
                IsEachTime = added is { IsEachTime: true } && FeeKinds.IsService(kind), RecordedAtUtc = now,
                RecordedByName = BillingData.NameOf(currentUser, CentreFee.MaxRecordedByLength),
            };
            db.CentreFees.Add(fee);
            feeId = fee.Id;
        }
        db.FeePrices.Add(new FeePrice
        {
            Id = Guid.NewGuid(), OrganisationId = centre.OrganisationId, FeeId = feeId.Value, StartsOn = input.StartsOn!.Value, Amount = input.Amount!.Value,
            RecordedAtUtc = now, RecordedByName = BillingData.NameOf(currentUser, FeePrice.MaxRecordedByLength),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Somebody else added the same fee at the same moment: this price goes on theirs.
            db.ChangeTracker.Clear();
            var theirs = await db.CentreFees.Where(f => f.CentreId == centre.Id && f.Kind == kind).Select(f => f.Id).SingleAsync(cancellationToken);
            return await RecordAsync(db, centre, kind, theirs, null, input, cancellationToken);
        }
        return [];
    }
}
