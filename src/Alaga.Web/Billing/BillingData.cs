using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.CentreCalendars;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Identity;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Web.Billing;

/// <summary>A centre as the billing pages need it.</summary>
internal sealed record BillingCentreRow(Guid Id, Guid OrganisationId, string Name, string Province, string TimeZoneId, bool HasNoGrant, string? HowToPay);

/// <summary>
/// What the billing services read (Alberta plan, tasks 12 to 15): the centres a person may open, a
/// centre's price list, what each child's bill is worked out from, one-time charges, invoices and payments.
/// Rows go through the tenant-scoped context, so they stay in the organisation.
/// </summary>
internal static class BillingData
{
    /// <summary>The centres in Alberta whose fees and invoices the person may open, by name.</summary>
    public static async Task<IReadOnlyList<BillingCentreRow>> CentresAsync(AlagaDbContext db, CurrentUser currentUser, CancellationToken cancellationToken) =>
        [.. (await Rows(db.Centres.OrderBy(c => c.Name)).ToListAsync(cancellationToken)).Where(c => CanOpen(c, currentUser))];

    /// <summary>A centre, when it is in Alberta and its billing is the person's to open.</summary>
    public static async Task<BillingCentreRow?> CentreAsync(AlagaDbContext db, CurrentUser currentUser, Guid centreId, CancellationToken cancellationToken) =>
        await Rows(db.Centres.Where(c => c.Id == centreId)).SingleOrDefaultAsync(cancellationToken) is { } centre && CanOpen(centre, currentUser) ? centre : null;

    /// <summary>A centre's price list, with the province's limits in a month when they bind it.</summary>
    public static async Task<PriceList> PricesAsync(AlagaDbContext db, BillingCentreRow centre, DateOnly month, CancellationToken cancellationToken)
    {
        var fees = await db.CentreFees.AsNoTracking().Include(f => f.Prices).Where(f => f.CentreId == centre.Id).ToListAsync(cancellationToken);
        return new PriceList(
            [.. fees.Select(f => new FeeRow(f.Id, f.Kind, f.Name, f.IsEachTime, f.LastMonth,
                    [.. f.Prices.Select(p => new PriceRow(p.StartsOn, p.Amount, p.RecordedAtUtc, p.RecordedByName))]))
                .OrderBy(f => f.Kind).ThenBy(f => f.Title, StringComparer.CurrentCultureIgnoreCase)],
            centre.HasNoGrant ? null : await RuleAsync(db, centre.Province, month, cancellationToken));
    }

    /// <summary>
    /// The province's limits in a month: the latest that have started. Past the last day they were set for
    /// they are still the best known, and <see cref="PriceList.IsKnown"/> tells.
    /// </summary>
    public static async Task<ParentFeeRule?> RuleAsync(AlagaDbContext db, string province, DateOnly month, CancellationToken cancellationToken) =>
        await db.ParentFeeRules.AsNoTracking()
            .Where(r => r.Province == province && r.EffectiveFrom <= month)
            .OrderByDescending(r => r.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// The children a centre bills in a month, by name: those with a room there, and those who come to it
    /// or leave it that month. A child taken out of their room is still billed up to the last day recorded
    /// for them.
    /// </summary>
    /// <param name="childId">One child only, whether or not they are at the centre that month.</param>
    /// <param name="alsoIds">Children to add though they aren't at the centre that month, such as one who left with a charge to pay.</param>
    public static async Task<IReadOnlyList<BilledChild>> ChildrenAsync(
        AlagaDbContext db, Guid centreId, DateOnly month, Guid? childId, CancellationToken cancellationToken, IReadOnlyCollection<Guid>? alsoIds = null)
    {
        alsoIds ??= [];
        var last = ClaimCalendar.LastDayOf(month);
        // A move still to come counts too: next month's bill is made before it.
        var moves = await db.ChildMoves.AsNoTracking()
            .Where(m => m.CancelledAtUtc == null && (m.FromCentreId == centreId || m.ToCentreId == centreId) && (childId == null || m.ChildId == childId))
            .Select(m => new { m.ChildId, m.FromCentreId, m.MovesOn, m.MovedAtUtc, m.ToRoomId })
            .ToListAsync(cancellationToken);
        var moving = moves.Select(m => m.ChildId).Distinct().ToList();
        var children = await db.Children.AsNoTracking()
            .Where(c => (c.CentreId == centreId || moving.Contains(c.Id) || alsoIds.Contains(c.Id)) && (childId == null || c.Id == childId))
            .Select(c => new { c.Id, c.CentreId, c.FirstName, c.LastName, c.StartDate, c.RoomId })
            .ToListAsync(cancellationToken);
        var ids = children.Select(c => c.Id).ToList();
        var weeks = await ChildScheduleService.AllAsync(db, ids, cancellationToken);
        var calendar = await CalendarService.OfAsync(db, centreId, month, last, cancellationToken);
        var programs = (await db.Rooms.AsNoTracking().Select(r => new { r.Id, r.AgeGroup }).ToListAsync(cancellationToken))
            .ToDictionary(r => r.Id, r => AgeGroups.ProgramOf(r.AgeGroup));
        var lastRooms = await LastRoomsAsync(db, centreId, [.. children.Where(c => c.RoomId is null).Select(c => c.Id)], cancellationToken);
        var billings = (await db.ChildBillings.AsNoTracking().Where(b => b.CentreId == centreId && ids.Contains(b.ChildId)).ToListAsync(cancellationToken))
            .ToLookup(b => b.ChildId, RowOf);
        var contacts = await ContactsAsync(db, ids, cancellationToken);
        var services = (await db.ServiceChoices.AsNoTracking().Where(s => ids.Contains(s.ChildId)).OrderBy(s => s.FirstMonth).ToListAsync(cancellationToken))
            .ToLookup(s => s.ChildId, RowOf);
        var subsidies = (await db.ChildSubsidies.AsNoTracking()
                .Where(s => ids.Contains(s.ChildId) && s.TakenBackAtUtc == null)
                .OrderByDescending(s => s.RecordedAtUtc)
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.ChildId, RowOf);

        var billed = new List<BilledChild>();
        foreach (var child in children)
        {
            var theirs = moves.Where(m => m.ChildId == child.Id).OrderBy(m => m.MovesOn).ToList();
            var movedIn = theirs.LastOrDefault(m => m.FromCentreId != centreId && m.MovesOn <= last);
            DateOnly? movedOut = theirs.Where(m => m.FromCentreId == centreId && (movedIn is null || m.MovesOn > movedIn.MovesOn)).Select(m => (DateOnly?)m.MovesOn).Min();
            // Whoever first comes to this centre by a move after the month isn't here in it.
            var comesLater = movedIn is null && theirs.Count > 0 && theirs[0].FromCentreId != centreId;
            // Until a move is made, the child's room is still the old centre's.
            var roomId = movedIn is { MovedAtUtc: null } ? movedIn.ToRoomId : child.RoomId;
            var billing = ChildBills.InForce(billings[child.Id], month);
            var lastDay = Earlier(movedOut?.AddDays(-1), billing?.LastDay);
            var firstDay = movedIn?.MovesOn ?? child.StartDate;
            var isHere = !comesLater && (firstDay is null || firstDay <= last)
                && (lastDay is { } until ? until >= month : roomId is not null)
                && (child.CentreId == centreId || movedIn is not null || movedOut is not null);
            if (!isHere && childId is null && !alsoIds.Contains(child.Id))
            {
                continue;
            }
            var people = contacts.GetValueOrDefault(child.Id) ?? [];
            var room = roomId ?? lastRooms.GetValueOrDefault(child.Id);
            billed.Add(new BilledChild(
                child.Id, $"{child.FirstName} {child.LastName}", room is { } theRoom ? programs.GetValueOrDefault(theRoom) : null, firstDay, lastDay,
                weeks.GetValueOrDefault(child.Id) ?? [], billing,
                billing?.PayerContactId is { } payer ? people.FirstOrDefault(p => p.ContactId == payer) : ChildBills.DefaultPayer(people),
                [.. services[child.Id]], [.. subsidies[child.Id]], isHere, calendar, room));
        }
        return [.. billed.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>
    /// The room each child was last checked in to at a centre. It tells the kind of care of a child who left
    /// and was taken out of their room since.
    /// </summary>
    private static async Task<Dictionary<Guid, Guid?>> LastRoomsAsync(AlagaDbContext db, Guid centreId, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken) =>
        childIds.Count == 0
            ? []
            : await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.CentreId == centreId && e.Kind == AttendanceKind.ChildCheckedIn && e.RoomId != null && e.ChildId != null && childIds.Contains(e.ChildId.Value))
                .GroupBy(e => e.ChildId!.Value)
                .Select(g => new { ChildId = g.Key, g.OrderByDescending(e => e.OccurredAtUtc).First().RoomId })
                .ToDictionaryAsync(g => g.ChildId, g => g.RoomId, cancellationToken);

    /// <summary>The last day recorded for the children leaving a centre, as it stood in a month.</summary>
    public static async Task<Dictionary<Guid, DateOnly>> LastDaysAsync(AlagaDbContext db, Guid centreId, DateOnly month, CancellationToken cancellationToken) =>
        (await db.ChildBillings.AsNoTracking().Where(b => b.CentreId == centreId && b.StartsOn <= month).ToListAsync(cancellationToken))
        .GroupBy(b => b.ChildId)
        .Select(g => (ChildId: g.Key, ChildBills.InForce(g.Select(RowOf), month)?.LastDay))
        .Where(l => l.LastDay is not null)
        .ToDictionary(l => l.ChildId, l => l.LastDay!.Value);

    /// <summary>The earlier of two days, or the one there is.</summary>
    public static DateOnly? Earlier(DateOnly? one, DateOnly? other) => one is null || other < one ? other : one;

    /// <summary>The people on each child's record, as someone an invoice can go to: guardians first.</summary>
    public static async Task<Dictionary<Guid, List<PayerRow>>> ContactsAsync(AlagaDbContext db, IReadOnlyCollection<Guid> childIds, CancellationToken cancellationToken) =>
        (await db.ChildContacts.AsNoTracking()
            .Where(l => childIds.Contains(l.ChildId))
            .Select(l => new
            {
                l.ChildId, l.ContactId, l.Contact.FullName, l.Contact.Email, AccountEmail = l.Contact.User!.Email, l.Contact.UserId, l.IsGuardian, l.Pickup, l.Contact.CreatedAtUtc,
                l.Contact.User!.Language,
            })
            .ToListAsync(cancellationToken))
        .GroupBy(l => l.ChildId)
        .ToDictionary(g => g.Key, g => g
            .Select(l => new PayerRow(l.ContactId, l.FullName, l.AccountEmail ?? l.Email, l.UserId is not null, l.IsGuardian, l.Pickup == PickupPermission.MayNotPickUp, l.CreatedAtUtc, l.Language))
            .OrderByDescending(p => p.IsGuardian).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList());

    /// <summary>
    /// Those of a child's people who can be chosen to pay, or to have agreed to a service. Somebody who must
    /// never be given the child can pay for them, but it is for the people who see the child's record to
    /// choose them: a billing admin doesn't learn of them here.
    /// </summary>
    public static IReadOnlyList<PayerRow> ToChooseFrom(IEnumerable<PayerRow>? people, PayerRow? payer, CurrentUser currentUser, Guid centreId) =>
        [.. (people ?? []).Where(p => !p.MayNotPickUp || p.ContactId == payer?.ContactId || ChildrenAccess.CanSee(currentUser.User, centreId))];

    /// <summary>A centre's one-time charges that weren't taken back, by day, each with the invoice it is on, if any.</summary>
    /// <param name="from">The first day to go back to for those on an invoice. Those on none yet are always there.</param>
    /// <param name="childId">One child's only.</param>
    public static async Task<IReadOnlyList<ChargeRow>> ChargesAsync(AlagaDbContext db, Guid centreId, DateOnly? from, Guid? childId, CancellationToken cancellationToken) =>
        [.. (await db.ChildCharges.AsNoTracking()
                .Where(c => c.CentreId == centreId && c.TakenBackAtUtc == null && (childId == null || c.ChildId == childId))
                .Select(c => new
                {
                    Charge = c,
                    Invoice = db.InvoiceLines.Where(l => l.ChargeId == c.Id && l.BilledFor != null)
                        .Join(db.Invoices, l => l.InvoiceId, i => i.Id, (l, i) => new { i.Id, i.Number }).FirstOrDefault(),
                })
                .Where(c => c.Invoice == null || (from != null && c.Charge.ChargedOn >= from))
                .ToListAsync(cancellationToken))
            .Select(c => new ChargeRow(c.Charge.Id, c.Charge.ChildId, c.Charge.Kind, c.Charge.FeeId, c.Charge.Note, c.Charge.ChargedOn, c.Charge.Amount,
                c.Charge.AgreedByName, c.Charge.AgreedOn, c.Charge.RecordedAtUtc, c.Charge.RecordedByName, c.Invoice?.Id, c.Invoice?.Number))
            .OrderBy(c => c.ChargedOn).ThenBy(c => c.RecordedAtUtc)];

    /// <summary>The invoices a query picks, with their lines, by number.</summary>
    public static async Task<IReadOnlyList<InvoiceRow>> InvoicesAsync(IQueryable<Invoice> invoices, CancellationToken cancellationToken) =>
        [.. (await invoices.AsNoTracking().Include(i => i.Lines).OrderBy(i => i.Number).ToListAsync(cancellationToken)).Select(RowOf)];

    /// <summary>What the invoices that stand ask of each person who pays at a centre, by who they are.</summary>
    /// <param name="payerIds">Of these people only, or of everybody when null.</param>
    public static async Task<ILookup<Guid, BilledAmount>> BilledAsync(
        AlagaDbContext db, Guid centreId, IReadOnlyCollection<Guid>? payerIds, CancellationToken cancellationToken) =>
        (await db.Invoices.AsNoTracking()
            .Where(i => i.CentreId == centreId && i.CancelledAtUtc == null && (payerIds == null || payerIds.Contains(i.PayerContactId)))
            .Select(i => new { i.PayerContactId, i.Id, i.Number, i.DueOn, i.Total })
            .ToListAsync(cancellationToken))
        .ToLookup(i => i.PayerContactId, i => new BilledAmount(i.Id, i.Number, i.DueOn, i.Total));

    /// <summary>What was paid at a centre and given back, the last day first, without what was taken back.</summary>
    /// <param name="payerIds">By these people only, or by everybody when null.</param>
    public static async Task<IReadOnlyList<PaymentRow>> PaymentsAsync(
        AlagaDbContext db, Guid centreId, IReadOnlyCollection<Guid>? payerIds, CancellationToken cancellationToken) =>
        [.. (await db.FamilyPayments.AsNoTracking()
                .Where(p => p.CentreId == centreId && p.TakenBackAtUtc == null && (payerIds == null || payerIds.Contains(p.PayerContactId)))
                .ToListAsync(cancellationToken))
            .Select(p => new PaymentRow(p.Id, p.PayerContactId, p.PaidOn, p.Method, p.Amount, p.Reference, p.RecordedAtUtc, p.RecordedByName))
            .OrderByDescending(p => p.PaidOn).ThenByDescending(p => p.RecordedAtUtc)];

    /// <summary>What the families of a centre owe it in all.</summary>
    /// <param name="today">Today at the centre.</param>
    public static async Task<CentreBalance> BalanceAsync(AlagaDbContext db, Guid centreId, DateOnly today, CancellationToken cancellationToken)
    {
        var billed = await BilledAsync(db, centreId, payerIds: null, cancellationToken);
        var payments = (await PaymentsAsync(db, centreId, payerIds: null, cancellationToken)).ToLookup(p => p.PayerContactId, p => p.Amount);
        return CentreBalance.Of(billed.Select(b => FamilyAccount.Make(b.Key, "", [], [.. b], Accounts.Settle([.. b], payments[b.Key].Sum()), today)));
    }

    /// <summary>How much of each invoice that stands is settled, for the people who pay at a centre, by the invoice's id.</summary>
    public static async Task<IReadOnlyDictionary<Guid, decimal>> PaidAsync(
        AlagaDbContext db, Guid centreId, IReadOnlyCollection<Guid> payerIds, CancellationToken cancellationToken)
    {
        if (payerIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }
        var billed = await BilledAsync(db, centreId, payerIds, cancellationToken);
        var payments = (await PaymentsAsync(db, centreId, payerIds, cancellationToken)).ToLookup(p => p.PayerContactId, p => p.Amount);
        return billed.SelectMany(b => Accounts.Settle([.. b], payments[b.Key].Sum()).Paid).ToDictionary(p => p.Key, p => p.Value);
    }

    public static InvoiceRow RowOf(Invoice i) => new(
        i.Id, i.CentreId, i.CentreName, i.Number, i.Month, i.PayerContactId, i.PayerName, i.HowToPay, i.IssuedOn, i.DueOn, i.Total, i.IssuedAtUtc, i.IssuedByName,
        i.EmailedAtUtc, i.EmailedTo, i.CancelledAtUtc, i.CancelledByName, i.CancelReason,
        [.. i.Lines.OrderBy(l => l.Position).Select(l => new InvoiceLineRow(l.ChildId, l.ChildName, new BillLine(
            l.Kind, l.Amount, l.Fee, l.Name, Charge: l.Charge is { } charge ? new OneTimeCharge(l.ChargeId!.Value, charge, l.Note, l.ChargedOn!.Value) : null), l.BilledFor))]);

    public static BillingRow RowOf(ChildBilling b) =>
        new(b.Id, b.StartsOn, b.PayerContactId, b.FeeId, b.OwnAmount, b.NoInvoice, b.Reason, b.LastDay, b.RecordedAtUtc, b.RecordedByName);

    public static ServiceRow RowOf(ServiceChoice s) =>
        new(s.Id, s.FeeId, s.FirstMonth, s.LastMonth, s.AgreedByName, s.AgreedOn, s.RecordedAtUtc, s.RecordedByName);

    public static SubsidyRow RowOf(ChildSubsidy s) => new(s.Id, s.FirstMonth, s.LastMonth, s.Amount, s.Reference, s.RecordedAtUtc, s.RecordedByName);

    /// <summary>The name a change is recorded under.</summary>
    public static string NameOf(CurrentUser currentUser, int maxLength)
    {
        var name = AlagaClaims.DisplayNameOf(currentUser.User);
        name = string.IsNullOrWhiteSpace(name) ? "A staff member" : name.Trim();
        return name.Length <= maxLength ? name : name[..maxLength];
    }

    private static IQueryable<BillingCentreRow> Rows(IQueryable<Centre> centres) =>
        centres.AsNoTracking().Select(c => new BillingCentreRow(c.Id, c.OrganisationId, c.Name, c.Province, c.TimeZoneId, c.HasNoGrant, c.HowToPay));

    private static bool CanOpen(BillingCentreRow centre, CurrentUser currentUser) =>
        BillingAccess.AppliesIn(centre.Province) && BillingAccess.CanOpen(currentUser.User, centre.Id);
}
