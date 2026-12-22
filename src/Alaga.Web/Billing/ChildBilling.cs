using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>Every child's bill for a month at a centre.</summary>
/// <param name="LimitsEndOn">The last day the province has set its limits for, when the month is after it.</param>
public sealed record BillingMonth(Guid CentreId, string CentreName, DateOnly Month, DateOnly Today, DateOnly? LimitsEndOn, IReadOnlyList<ChildBill> Bills);

/// <summary>How a child is billed at a centre, as their billing page shows it.</summary>
/// <param name="CanSeeChild">Whether the person may open the child's own page: a billing admin may not.</param>
/// <param name="People">Who the invoice can go to, or who can agree to a service: the people on the child's record.</param>
/// <param name="History">What was recorded about their billing, the last first.</param>
/// <param name="Services">The optional services charged each month, stopped ones included.</param>
/// <param name="Charges">The one-time charges for them that are on no invoice yet.</param>
/// <param name="Invoices">The invoices sent in the last year with them on it, the last first.</param>
public sealed record ChildBillingSheet(
    Guid CentreId, string CentreName, string TimeZoneId, DateOnly Month, DateOnly Today, DateOnly? LimitsEndOn, bool CanSeeChild, ChildBill Bill, BillingRow? Billing,
    PriceList Prices, IReadOnlyList<PayerRow> People, IReadOnlyList<BillingRow> History, IReadOnlyList<ServiceRow> Services, IReadOnlyList<SubsidyRow> Subsidies,
    IReadOnlyList<ChargeRow> Charges, IReadOnlyList<InvoiceRow> Invoices);

/// <summary>How a child is billed from a month on, to record.</summary>
public sealed record BillingInput(DateOnly? StartsOn, Guid? PayerContactId, Guid? FeeId, decimal? OwnAmount, bool NoInvoice, string? Reason, DateOnly? LastDay);

/// <summary>An optional service the family chose, to record.</summary>
public sealed record ServiceInput(Guid? FeeId, DateOnly? FirstMonth, Guid? AgreedByContactId, DateOnly? AgreedOn);

/// <summary>A subsidy the family was approved for, to record.</summary>
public sealed record SubsidyInput(DateOnly? FirstMonth, DateOnly? LastMonth, decimal? Amount, string? Reference);

/// <summary>What can be recorded about how a child is billed (Alberta plan, task 13).</summary>
public static class ChildBillingRules
{
    /// <summary>The province's page about the subsidy.</summary>
    public const string SubsidyPage = "https://www.alberta.ca/child-care-subsidy-program";

    /// <summary>The longest a subsidy is approved for at once: "up to 12 months" (alberta.ca, "Child Care Subsidy Program", read Dec 22, 2026).</summary>
    public const int MaxSubsidyMonths = 12;

    /// <summary>What is wrong with how a child would be billed, in the form's order, or nothing.</summary>
    /// <param name="people">Who is on the child's record.</param>
    /// <param name="limit">The province's limit on the fee that would apply, if there is one.</param>
    public static IReadOnlyList<string> Check(BillingInput input, IReadOnlyList<PayerRow> people, PriceList prices, decimal? limit, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(people);
        ArgumentNullException.ThrowIfNull(prices);
        var problems = new List<string>();
        if (input.StartsOn is not { } startsOn || !BillingCalendar.MonthsToStart(today).Contains(startsOn))
        {
            problems.Add(Words.Of("Choose the month it starts."));
            startsOn = DateOnly.MinValue;
        }
        if (input.PayerContactId is { } payer && people.All(p => p.ContactId != payer))
        {
            problems.Add(Words.Of("Choose who pays from the people on the child's record."));
        }
        if (input.FeeId is { } feeId && (prices.Find(feeId) is not { } fee || !FeeKinds.IsCare(fee.Kind) || !fee.IsOfferedIn(startsOn)))
        {
            problems.Add(Words.Of("Choose a fee that is on the price list then."));
        }
        if (input.OwnAmount is not null && !input.NoInvoice)
        {
            if (FeeRules.CheckAmount(input.OwnAmount) is { } problem)
            {
                problems.Add(problem);
            }
            else if (limit is { } most && input.OwnAmount > most)
            {
                problems.Add(Words.Of("The province's limit is {0} a month.", Money.Format(most)));
            }
        }
        var reason = input.Reason?.Trim();
        if ((input.NoInvoice || input.OwnAmount is not null) && string.IsNullOrEmpty(reason))
        {
            problems.Add(input.NoInvoice ? Words.Of("Enter why there is no invoice.") : Words.Of("Enter why they pay another amount."));
        }
        else if (reason?.Length > ChildBilling.MaxReasonLength)
        {
            problems.Add(Words.Of("Keep the reason to {0} characters.", ChildBilling.MaxReasonLength));
        }
        if (input.LastDay is { } last && last < startsOn)
        {
            problems.Add(Words.Of("The last day is before {0}, the month this starts.", ClaimCalendar.Name(startsOn)));
        }
        return problems;
    }

    /// <summary>What is wrong with a service to record, in the form's order, or nothing.</summary>
    /// <param name="chosen">What the family chose before.</param>
    public static IReadOnlyList<string> Check(ServiceInput input, IReadOnlyList<PayerRow> people, PriceList prices, IReadOnlyList<ServiceRow> chosen, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(prices);
        ArgumentNullException.ThrowIfNull(chosen);
        var problems = new List<string>();
        var month = input.FirstMonth is { } first && BillingCalendar.MonthsToStart(today).Contains(first) ? first : (DateOnly?)null;
        if (input.FeeId is not { } feeId || prices.Find(feeId) is not { IsEachTime: false } fee || !FeeKinds.IsService(fee.Kind) || (month is { } from && !fee.IsOfferedIn(from)))
        {
            problems.Add(Words.Of("Choose the service."));
        }
        else if (chosen.FirstOrDefault(s => s.FeeId == feeId && (s.LastMonth is null || s.LastMonth >= (month ?? DateOnly.MinValue))) is { } already)
        {
            problems.Add(already.LastMonth is { } until
                ? Words.Of("They have {0} until {1} already.", fee.Title, ClaimCalendar.Name(until))
                : Words.Of("They have {0} already.", fee.Title));
        }
        if (month is null)
        {
            problems.Add(Words.Of("Choose the first month it is charged."));
        }
        if (people.All(p => p.ContactId != input.AgreedByContactId || !p.IsGuardian))
        {
            problems.Add(Words.Of("Choose the parent or guardian who agreed to it."));
        }
        if (input.AgreedOn is not { } agreedOn || agreedOn > today)
        {
            problems.Add(Words.Of("Enter the day they agreed, today or earlier."));
        }
        return problems;
    }

    /// <summary>What is wrong with a subsidy to record, in the form's order, or nothing.</summary>
    /// <param name="recorded">Those on file, which can't cover the same month.</param>
    public static IReadOnlyList<string> Check(SubsidyInput input, IReadOnlyList<SubsidyRow> recorded, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(recorded);
        var problems = new List<string>();
        var months = SubsidyMonths(today);
        if (input.FirstMonth is not { } first || !months.Contains(first) || input.LastMonth is not { } last || !months.Contains(last))
        {
            problems.Add(Words.Of("Choose the first and the last month on the approval letter."));
        }
        else if (last < first)
        {
            problems.Add(Words.Of("The last month is before the first."));
        }
        else if (last >= first.AddMonths(MaxSubsidyMonths))
        {
            problems.Add(Words.Of("The province approves up to {0} months at a time. Check the months.", MaxSubsidyMonths));
        }
        else if (recorded.FirstOrDefault(s => s.FirstMonth <= last && first <= s.LastMonth) is { } other)
        {
            problems.Add(Words.Of("There is a subsidy on file for {0} to {1}. Take it back first, or change the months.", ClaimCalendar.Name(other.FirstMonth), ClaimCalendar.Name(other.LastMonth)));
        }
        if (input.Amount is <= 0)
        {
            problems.Add(Words.Of("Enter the amount."));
        }
        else if (FeeRules.CheckAmount(input.Amount) is { } problem)
        {
            problems.Add(problem);
        }
        if (input.Reference?.Trim().Length > ChildSubsidy.MaxReferenceLength)
        {
            problems.Add(Words.Of("Keep the number to {0} characters.", ChildSubsidy.MaxReferenceLength));
        }
        return problems;
    }

    /// <summary>The months an approval letter can start or end in, oldest first: a year back, as the province can pay for months gone by, to a year ahead.</summary>
    public static IReadOnlyList<DateOnly> SubsidyMonths(DateOnly today) =>
        [.. Enumerable.Range(-BillingCalendar.MonthsBack, BillingCalendar.MonthsBack + BillingCalendar.MonthsAhead + 1).Select(ahead => ClaimCalendar.MonthOf(today).AddMonths(ahead))];

    /// <summary>The months a service can end with, oldest first: the month before it started, for one never charged, to a year ahead.</summary>
    public static IReadOnlyList<DateOnly> MonthsToStop(ServiceRow service, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(service);
        return [.. BillingCalendar.MonthsToStart(today).Where(m => m >= service.FirstMonth.AddMonths(-1))];
    }
}

/// <summary>
/// How each child at an Alberta centre is billed (Alberta plan, task 13): the fee Alaga works out from
/// their usual week and the price list (<see cref="ChildBills"/>), who pays, the optional services the
/// family chose and their subsidy. The centre's owner, director and billing admins
/// (<see cref="BillingAccess"/>) see and change it. A change starts with a month and is a new row, so an
/// earlier month keeps what applied to it, and each lands in the audit log.
/// </summary>
public sealed class ChildBillingService(IDbContextFactory<AlagaDbContext> dbFactory, CurrentUser currentUser, TimeProvider time)
{
    public const string ChildNotFound = "That child wasn't found at this centre.";

    public const string EntryNotFound = "That entry wasn't found, or was already ended.";

    /// <summary>The centres whose children's fees the person may open, by name.</summary>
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

    /// <summary>Every child's bill for a month, by name, or null when the centre isn't the person's to open.</summary>
    public async Task<BillingMonth?> MonthAsync(Guid centreId, DateOnly month, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return null;
        }
        month = ClaimCalendar.MonthOf(month);
        var prices = await BillingData.PricesAsync(db, centre, month, cancellationToken);
        var children = await BillingData.ChildrenAsync(db, centreId, month, childId: null, cancellationToken);
        return new BillingMonth(centre.Id, centre.Name, month, TodayAt(centre), LimitsEndOn(prices, month), [.. children.Select(c => ChildBills.Make(c, prices, month))]);
    }

    /// <summary>How a child is billed at a centre, with their bill for a month, or null when it isn't the person's to open.</summary>
    public async Task<ChildBillingSheet?> ChildAsync(Guid centreId, Guid childId, DateOnly month, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        month = ClaimCalendar.MonthOf(month);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre
            || (await BillingData.ChildrenAsync(db, centreId, month, childId, cancellationToken)).SingleOrDefault() is not { } child)
        {
            return null;
        }
        var prices = await BillingData.PricesAsync(db, centre, month, cancellationToken);
        var yearAgo = TodayAt(centre).AddYears(-1);
        var history = (await db.ChildBillings.AsNoTracking()
                .Where(b => b.CentreId == centreId && b.ChildId == childId)
                .OrderByDescending(b => b.StartsOn).ThenByDescending(b => b.RecordedAtUtc)
                .ToListAsync(cancellationToken))
            .Select(BillingData.RowOf).ToList();
        return new ChildBillingSheet(
            centre.Id, centre.Name, centre.TimeZoneId, month, TodayAt(centre), LimitsEndOn(prices, month), ChildrenAccess.CanSee(currentUser.User, centreId),
            ChildBills.Make(child, prices, month), child.Billing, prices, await PeopleAsync(db, centreId, child, cancellationToken), history,
            [.. child.Services.Where(s => prices.Find(s.FeeId) is not null)], child.Subsidies,
            await BillingData.ChargesAsync(db, centreId, from: null, childId, cancellationToken),
            [.. (await BillingData.InvoicesAsync(
                db.Invoices.Where(i => i.CentreId == centreId && i.IssuedOn >= yearAgo && i.Lines.Any(l => l.ChildId == childId)), cancellationToken)).Reverse()]);
    }

    /// <summary>Records how a child is billed from a month on. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordAsync(Guid centreId, Guid childId, BillingInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var today = TodayAt(centre);
        var month = input.StartsOn ?? ClaimCalendar.MonthOf(today);
        if ((await BillingData.ChildrenAsync(db, centreId, month, childId, cancellationToken)).SingleOrDefault() is not { } child)
        {
            return [Words.Of(ChildNotFound)];
        }
        var now = time.GetUtcNow();
        var prices = await BillingData.PricesAsync(db, centre, month, cancellationToken);
        // The limit is that of the fee the change would lead to, which the usual week can decide.
        var fee = ChildBills.Make(child with { Billing = new BillingRow(Guid.Empty, month, null, input.FeeId, input.OwnAmount, false, null, input.LastDay, now, "") }, prices, month).Fee;
        var problems = ChildBillingRules.Check(input, await PeopleAsync(db, centreId, child, cancellationToken), prices, fee is null ? null : prices.LimitOf(fee.Kind), today);
        if (problems.Count > 0)
        {
            return problems;
        }
        db.ChildBillings.Add(new ChildBilling
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            CentreId = centreId,
            ChildId = childId,
            StartsOn = month,
            PayerContactId = input.PayerContactId,
            FeeId = input.FeeId,
            OwnAmount = input.NoInvoice ? null : input.OwnAmount,
            NoInvoice = input.NoInvoice,
            Reason = (input.NoInvoice || input.OwnAmount is not null) ? input.Reason!.Trim() : null,
            LastDay = input.LastDay,
            RecordedAtUtc = now,
            RecordedByName = BillingData.NameOf(currentUser, ChildBilling.MaxRecordedByLength),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Records an optional service a family chose. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> ChooseServiceAsync(Guid centreId, Guid childId, ServiceInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var today = TodayAt(centre);
        var month = input.FirstMonth ?? ClaimCalendar.MonthOf(today);
        if ((await BillingData.ChildrenAsync(db, centreId, month, childId, cancellationToken)).SingleOrDefault() is not { } child)
        {
            return [Words.Of(ChildNotFound)];
        }
        var people = await PeopleAsync(db, centreId, child, cancellationToken);
        var problems = ChildBillingRules.Check(input, people, await BillingData.PricesAsync(db, centre, month, cancellationToken), child.Services, today);
        if (problems.Count > 0)
        {
            return problems;
        }
        var agreedBy = people.First(p => p.ContactId == input.AgreedByContactId).Name;
        db.ServiceChoices.Add(new ServiceChoice
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            ChildId = childId,
            FeeId = input.FeeId!.Value,
            FirstMonth = month,
            AgreedByName = agreedBy[..Math.Min(agreedBy.Length, ServiceChoice.MaxNameLength)],
            AgreedOn = input.AgreedOn!.Value,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = BillingData.NameOf(currentUser, ServiceChoice.MaxNameLength),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Recorded by somebody else a moment ago: it is there, as asked.
        }
        return [];
    }

    /// <summary>Stops an optional service after a month. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> StopServiceAsync(Guid centreId, Guid choiceId, DateOnly? lastMonth, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre
            || await db.ServiceChoices.SingleOrDefaultAsync(
                s => s.Id == choiceId && s.StoppedAtUtc == null && db.CentreFees.Any(f => f.Id == s.FeeId && f.CentreId == centreId), cancellationToken) is not { } choice)
        {
            return [Words.Of(EntryNotFound)];
        }
        if (lastMonth is not { } last || !ChildBillingRules.MonthsToStop(BillingData.RowOf(choice), TodayAt(centre)).Contains(last))
        {
            return [Words.Of("Choose the last month it is charged.")];
        }
        (choice.LastMonth, choice.StoppedAtUtc, choice.StoppedByName) = (last, time.GetUtcNow(), BillingData.NameOf(currentUser, ServiceChoice.MaxNameLength));
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Records the subsidy on a family's approval letter. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> RecordSubsidyAsync(Guid centreId, Guid childId, SubsidyInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre)
        {
            return [Words.Of(BillingAccess.CentreNotFound)];
        }
        var today = TodayAt(centre);
        if ((await BillingData.ChildrenAsync(db, centreId, ClaimCalendar.MonthOf(today), childId, cancellationToken)).SingleOrDefault() is not { } child)
        {
            return [Words.Of(ChildNotFound)];
        }
        var problems = ChildBillingRules.Check(input, child.Subsidies, today);
        if (problems.Count > 0)
        {
            return problems;
        }
        var reference = input.Reference?.Trim();
        db.ChildSubsidies.Add(new ChildSubsidy
        {
            Id = Guid.NewGuid(),
            OrganisationId = centre.OrganisationId,
            ChildId = childId,
            FirstMonth = input.FirstMonth!.Value,
            LastMonth = input.LastMonth!.Value,
            Amount = input.Amount!.Value,
            Reference = string.IsNullOrEmpty(reference) ? null : reference,
            RecordedAtUtc = time.GetUtcNow(),
            RecordedByName = BillingData.NameOf(currentUser, ChildSubsidy.MaxNameLength),
        });
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    /// <summary>Takes back a subsidy recorded by mistake or withdrawn. Nothing when saved; otherwise what is wrong.</summary>
    public async Task<IReadOnlyList<string>> TakeBackSubsidyAsync(Guid centreId, Guid childId, Guid subsidyId, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        if (await BillingData.CentreAsync(db, currentUser, centreId, cancellationToken) is not { } centre
            || (await BillingData.ChildrenAsync(db, centreId, ClaimCalendar.MonthOf(TodayAt(centre)), childId, cancellationToken)).Count == 0
            || await db.ChildSubsidies.SingleOrDefaultAsync(s => s.Id == subsidyId && s.ChildId == childId && s.TakenBackAtUtc == null, cancellationToken) is not { } subsidy)
        {
            return [Words.Of(EntryNotFound)];
        }
        (subsidy.TakenBackAtUtc, subsidy.TakenBackByName) = (time.GetUtcNow(), BillingData.NameOf(currentUser, ChildSubsidy.MaxNameLength));
        await db.SaveChangesAsync(cancellationToken);
        return [];
    }

    private DateOnly TodayAt(BillingCentreRow centre) => CentreTime.DayAt(time.GetUtcNow(), centre.TimeZoneId);

    private static DateOnly? LimitsEndOn(PriceList prices, DateOnly month) =>
        prices.Rule is { } rule && !PriceList.IsKnown(rule, month) ? rule.EffectiveTo : null;

    private async Task<IReadOnlyList<PayerRow>> PeopleAsync(AlagaDbContext db, Guid centreId, BilledChild child, CancellationToken cancellationToken) =>
        BillingData.ToChooseFrom((await BillingData.ContactsAsync(db, [child.Id], cancellationToken)).GetValueOrDefault(child.Id), child.Payer, currentUser, centreId);
}
