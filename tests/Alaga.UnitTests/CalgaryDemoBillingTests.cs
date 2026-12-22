using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Billing = Alaga.Data.Demo.CalgaryDemoBilling;
using Demo = Alaga.Data.Demo.CalgaryDemoData;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 17: the demo Calgary centre's prices, invoices and payments, checked by Alaga's own
/// rules. Whatever month it is first made in, its price list is one the app would take, each invoice is the
/// one the app would make, and what is owed is what the demo says.
/// </summary>
public class CalgaryDemoBillingTests
{
    private static readonly DateTimeOffset Recorded = DateTimeOffset.UnixEpoch;

    public static TheoryData<DateOnly> DaysMade() => CalgaryDemoDataTests.DaysMade();

    private static DateOnly FirstMonth(DateOnly madeOn) => ClaimCalendar.MonthOf(madeOn);

    private static PriceList Prices(DateOnly madeOn) => new(
        [.. Billing.Fees.Select(f => new FeeRow(f.Id, f.Kind, f.Name, f.IsEachTime, null, [new PriceRow(Demo.LastMonth(madeOn), f.Price, Recorded, "Demo data")]))],
        AlbertaFeeRules.Agreement2026);

    private static PayerRow Guardian(Demo.CalgaryChild child) =>
        new(child.GuardianId, child.Guardian.Name, child == Demo.Poppy ? "parent@calgary.alaga.test" : null, HasAccount: child == Demo.Poppy, IsGuardian: true, MayNotPickUp: false, Recorded);

    private static SubsidyInput Subsidy(DateOnly madeOn) =>
        new(Demo.LastMonth(madeOn), Demo.LastMonth(madeOn).AddMonths(Billing.ZainabSubsidyMonths - 1), Billing.ZainabSubsidy, Billing.ZainabSubsidyReference);

    /// <summary>A demo child as the billing pages read them from the database.</summary>
    private static BilledChild Billed(Demo.CalgaryChild child, DateOnly madeOn)
    {
        var (month, started) = (Demo.LastMonth(madeOn), madeOn.AddMonths(-child.StartedMonthsAgo));
        var subsidy = Subsidy(madeOn);
        return new BilledChild(
            child.Id, $"{child.FirstName} {child.LastName}", AgeGroups.ProgramOf(child.Room.AgeGroup), started, LastDay: null,
            [new UsualWeekRow(Demo.UsualWeekId(child), started, [.. Enum.GetValues<DayOfWeek>().Where(child.ComesOn).Select(d => new ScheduleDay(d, child.Arrives, child.Leaves))], Recorded, "Demo data")],
            Billing.Billings.Where(b => b.Child == child).Select(b => new BillingRow(b.Id, month, null, b.Fee?.Id, b.OwnAmount, false, b.Reason, null, Recorded, "Demo data")).SingleOrDefault(),
            Guardian(child),
            Billing.HotLunches.Contains(child) ? [new ServiceRow(Billing.HotLunchId(child), Billing.HotLunch.Id, month, null, child.Guardian.Name, month, Recorded, "Demo data")] : [],
            child == Demo.Zainab ? [new SubsidyRow(Billing.ZainabSubsidyId, subsidy.FirstMonth!.Value, subsidy.LastMonth!.Value, subsidy.Amount!.Value, subsidy.Reference, Recorded, "Demo data")] : []);
    }

    private static ChargeRow Charge(Billing.DemoTrip trip) =>
        new(trip.Id, trip.Child.Id, ChargeKind.Service, Billing.FieldTrip.Id, trip.Note, trip.On, Billing.FieldTrip.Price, trip.Child.Guardian.Name, trip.AgreedOn, Recorded, "Demo data");

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void ItsPriceList_AndWhatIsRecordedForEachChild_AreWhatTheAppWouldTake(DateOnly madeOn)
    {
        var (month, prices) = (Demo.LastMonth(madeOn), Prices(madeOn));
        foreach (var fee in Billing.Fees)
        {
            var price = new PriceInput(fee.Price, month);
            Assert.Empty(FeeRules.CheckPrice(price, prices.LimitOf(fee.Kind), madeOn));
            if (!FeeKinds.IsByHours(fee.Kind))
            {
                Assert.Empty(FeeRules.CheckFee(new FeeInput(fee.Kind, fee.Name, fee.IsEachTime, price), Billing.Fees.Where(f => f != fee && f.Name is not null).Select(f => f.Name!), madeOn));
            }
        }
        // Daycare's three fees, each once, so that every child's hours have one.
        Assert.Equal(FeeKinds.ByHours, Billing.Fees.Select(f => f.Kind).Where(FeeKinds.IsByHours));

        foreach (var billing in Billing.Billings)
        {
            var limit = prices.LimitOf(billing.Child == Demo.Layla ? FeeKind.FullTime : billing.Fee!.Kind);
            Assert.Empty(ChildBillingRules.Check(new BillingInput(month, null, billing.Fee?.Id, billing.OwnAmount, false, billing.Reason, null), [Guardian(billing.Child)], prices, limit, madeOn));
        }
        foreach (var child in Billing.HotLunches)
        {
            Assert.Empty(ChildBillingRules.Check(new ServiceInput(Billing.HotLunch.Id, month, child.GuardianId, month.AddDays(-12)), [Guardian(child)], prices, [], madeOn));
        }
        Assert.Empty(ChildBillingRules.Check(Subsidy(madeOn), [], madeOn));
        foreach (var trip in Billing.Trips(madeOn))
        {
            var child = new ChargeableChild(trip.Child.Id, trip.Child.FirstName, trip.Child.Room.Name, [Guardian(trip.Child)], Guardian(trip.Child));
            Assert.Empty(ChargeRules.Check(
                new ChargeInput(ChargeKind.Service, Billing.FieldTrip.Id, trip.On, null, trip.Note, trip.AgreedOn, [new ChargedChild(child.Id, trip.Child.GuardianId)]), [child], prices, [], madeOn));
            Assert.True(Demo.IsOpen(trip.On) && trip.Child.ComesOn(trip.On.DayOfWeek));
        }
    }

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void EachInvoice_IsWhatTheAppWouldMake_AndOnlyDylanCantBeBilled(DateOnly madeOn)
    {
        var (prices, billed) = (Prices(madeOn), new HashSet<string>());
        // Last month's and the first month's are there from the start; the two after are added in the months to come.
        foreach (var month in Enumerable.Range(-1, 4).Select(FirstMonth(madeOn).AddMonths))
        {
            var bills = Demo.Children.Select(c => ChildBills.Make(Billed(c, madeOn), prices, month)).ToList();
            var agreed = Billing.Trips(madeOn).Where(t => t.AgreedOn <= Billing.IssuedOn(month)).Select(Charge).ToList();

            var (drafts, unbilled) = InvoiceDrafts.Make(Demo.CentreId, month, bills, agreed, prices, billed);

            Assert.Equal("Dylan Price: The price list has several fees for: Out-of-school care. Choose theirs.", string.Join(" ", unbilled.Select(u => $"{u.Name}: {string.Join(" ", u.Problems)}")));
            Assert.Equal(Demo.Children.Count - 1, drafts.Count);
            foreach (var child in Demo.Children.Where(c => c != Demo.Dylan))
            {
                var draft = drafts.Single(d => d.Payer.ContactId == child.GuardianId);
                var lines = Billing.BillOf(child, month, madeOn);
                Assert.Equal(lines.Sum(l => l.Amount), draft.Total);
                Assert.Equal(
                    lines.Select(l => (l.Kind, l.Amount, l.Fee?.Kind, l.Fee?.Name, l.Trip?.Note, l.Trip?.On, (string?)InvoiceLine.KeyOf(l.Kind, Demo.CentreId, child.Id, month, l.ChoiceId, l.Trip?.Id))),
                    draft.Lines.Select(l => (l.Line.Kind, l.Line.Amount, l.Line.Fee, l.Line.Name, l.Line.Charge?.Note, l.Line.Charge?.On, l.BilledFor)));
                Assert.All(draft.Lines, l => Assert.True(billed.Add(l.BilledFor!)));
            }
            Assert.True(Demo.IsOpen(Billing.IssuedOn(month)) && Billing.IssuedOn(month) < month);
        }
        // Each trip was on one of them.
        Assert.All(Billing.Trips(madeOn), t => Assert.Contains(InvoiceLine.KeyOf(BillLineKind.Charge, default, default, default, chargeId: t.Id), billed));
    }

    [Theory]
    [MemberData(nameof(DaysMade))]
    public void OnlyTwoFamiliesOwe_AndOneHasACredit_FromTheFirstMonth(DateOnly madeOn)
    {
        var standing = new List<string>();
        var months = Enumerable.Range(-1, 3).Select(FirstMonth(madeOn).AddMonths).ToList();
        foreach (var child in Demo.Children.Where(c => c != Demo.Dylan))
        {
            var invoices = months.Select(m => new BilledAmount(Billing.InvoiceId(child, m), m.Month, m, Billing.BillOf(child, m, madeOn).Sum(l => l.Amount))).ToList();
            var payments = months.Select(m => (Month: m, Paid: Billing.PaymentOf(child, m, madeOn))).Where(p => p.Paid is not null).ToList();
            // Paid between the day the invoice went out and the day it was due, as somebody could have recorded it on that day.
            Assert.All(payments, p => Assert.InRange(p.Paid!.PaidOn, Billing.IssuedOn(p.Month).AddDays(1), p.Month));
            Assert.All(payments, p => Assert.Empty(PaymentRules.Check(
                new PaymentInput(child.GuardianId, false, p.Paid!.Amount, p.Paid.PaidOn, p.Paid.Method, p.Paid.Reference), new FamilyAccount(child.GuardianId, child.Guardian.Name, [], 0, 0, null), p.Paid.PaidOn)));

            var account = FamilyAccount.Make(child.GuardianId, child.Guardian.Name, [], invoices, Accounts.Settle(invoices, payments.Sum(p => p.Paid!.Amount)), FirstMonth(madeOn).AddDays(10));
            if (account.Balance != 0)
            {
                standing.Add($"{account.Name}: {Money.Format(account.Balance)}");
            }
        }

        // $126.25 of the $326.25 for Rowan's care and all $45 of the hot lunch are left.
        Assert.Equal(["Kate Fletcher: $171.25", "Hodan Osman: -$10.00", "Elisa Conti: $345.00"], standing);
    }
}
