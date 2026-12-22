using Alaga.Data.Entities;
using static Alaga.Data.Demo.CalgaryDemoData;

namespace Alaga.Data.Demo;

/// <summary>
/// What the demo centre in Calgary charges and what its families paid (Alberta plan, task 17): a price list
/// within the province's limits, the invoices of last month and this one, and next month's still to send.
/// Months count from the one the price list is first made in, called the first month below, so a demo centre
/// from before Alaga had invoices gets the same as a new one.
/// <para>
/// Four things are left for the director. Dylan's fee isn't chosen, so he can't be billed. In the first
/// month Rowan's mother paid part of her invoice and Chiara's none of it, and Zainab's paid $10 too much.
/// </para>
/// </summary>
public static class CalgaryDemoBilling
{
    /// <summary>A line of the price list, with its price from last month on.</summary>
    public sealed record DemoFee(int Number, FeeKind Kind, string? Name, decimal Price, bool IsEachTime = false)
    {
        public Guid Id => CalgaryDemoData.Id(21, Number);

        public Guid PriceId => CalgaryDemoData.Id(22, Number);
    }

    // The province's limits for the first two are in AlbertaFeeRules; a centre sets the others itself.
    public static readonly DemoFee FullTime = new(1, FeeKind.FullTime, null, 326.25m);
    public static readonly DemoFee PartTime = new(2, FeeKind.PartTime, null, 230);
    public static readonly DemoFee FewHours = new(3, FeeKind.UnderFiftyHours, null, 150);
    public static readonly DemoFee BeforeAndAfterSchool = new(4, FeeKind.OutOfSchool, "Before and after school", 430);
    public static readonly DemoFee AfterSchool = new(5, FeeKind.OutOfSchool, "After school", 345);
    public static readonly DemoFee HotLunch = new(6, FeeKind.Meals, "Hot lunch", 45);
    public static readonly DemoFee FieldTrip = new(7, FeeKind.FieldTrips, "Field trip", 18.50m, IsEachTime: true);

    public static readonly IReadOnlyList<DemoFee> Fees = [FullTime, PartTime, FewHours, BeforeAndAfterSchool, AfterSchool, HotLunch, FieldTrip];

    /// <summary>What every invoice says below its total. The address and the phone number are made up.</summary>
    public const string HowToPay =
        "Send an e-transfer to pay@prairiesky.example with your child's name, or bring a cheque to the office.\n"
        + "Prairie Sky Calgary, 100 Example Street SW, Calgary. Questions: 403-555-0190";

    /// <summary>What is recorded about a child's fee, where Alaga can't tell it from their hours: which one they have, or an amount of their own.</summary>
    public sealed record DemoBilling(CalgaryChild Child, DemoFee? Fee, decimal? OwnAmount = null, string? Reason = null)
    {
        public Guid Id => CalgaryDemoData.Id(23, Child.Number);
    }

    public static readonly IReadOnlyList<DemoBilling> Billings =
    [
        new(Aiden, BeforeAndAfterSchool), new(Zainab, BeforeAndAfterSchool), new(Lukas, AfterSchool), new(Chiara, AfterSchool),
        new(Layla, null, 300, "Staff discount: her mother keeps the centre's books"),
    ];

    /// <summary>The children who have the hot lunch each month.</summary>
    public static readonly IReadOnlyList<CalgaryChild> HotLunches = [Poppy, Theo, Kofi, Rowan, Nina, Mei, Oscar];

    /// <summary>The id of a family's choice of the hot lunch.</summary>
    public static Guid HotLunchId(CalgaryChild child) => Id(24, child.Number);

    /// <summary>The Child Care Subsidy for Zainab, for a year from last month.</summary>
    public static readonly Guid ZainabSubsidyId = Id(25, Zainab.Number);

    /// <summary>See <see cref="ZainabSubsidyId"/>.</summary>
    public const decimal ZainabSubsidy = 300;

    /// <summary>See <see cref="ZainabSubsidyId"/>.</summary>
    public const string ZainabSubsidyReference = "DEMO-CS-1042";

    /// <summary>See <see cref="ZainabSubsidyId"/>.</summary>
    public const int ZainabSubsidyMonths = 12;

    /// <summary>A field trip a parent agreed to.</summary>
    /// <param name="BilledIn">The first month whose invoice went out once they had agreed.</param>
    public sealed record DemoTrip(int Number, CalgaryChild Child, string Note, DateOnly On, DateOnly AgreedOn, DateOnly BilledIn)
    {
        public Guid Id => CalgaryDemoData.Id(26, Number);
    }

    /// <summary>
    /// Last month's trip, agreed to after that month's invoices had gone out, and one next month that is on no
    /// invoice yet.
    /// </summary>
    /// <param name="madeOn">The day the price list was first made.</param>
    public static IEnumerable<DemoTrip> Trips(DateOnly madeOn)
    {
        var (last, next) = (LastMonth(madeOn), LastMonth(madeOn).AddMonths(2));
        var (gone, coming) = (OpenFrom(last.AddDays(11)), OpenFrom(next.AddDays(11)));
        var agreedOn = IssuedOn(next) < madeOn ? IssuedOn(next) : madeOn.AddDays(-1);
        return
        [
            .. new[] { Mei, Oscar, Hugo }.Select((c, i) => new DemoTrip(1 + i, c, "Science centre", gone, gone.AddDays(-6), last.AddMonths(1))),
            .. new[] { Rowan, Nina }.Select((c, i) => new DemoTrip(11 + i, c, "Puppet theatre", coming, agreedOn, next)),
        ];
    }

    /// <summary>A line of an invoice.</summary>
    /// <param name="Fee">The line of the price list it is for, except for what the province pays.</param>
    /// <param name="ChoiceId">For a service by the month, the family's choice of it.</param>
    /// <param name="Trip">For a one-time charge, which it is.</param>
    public sealed record DemoLine(BillLineKind Kind, decimal Amount, DemoFee? Fee = null, Guid? ChoiceId = null, DemoTrip? Trip = null);

    /// <summary>
    /// What a child's family is billed for a month, or nothing for Dylan. Alaga's own rules (<c>ChildBills</c>,
    /// in the web app) come to the same, which the tests check.
    /// </summary>
    /// <param name="madeOn">See <see cref="Trips"/>.</param>
    public static IReadOnlyList<DemoLine> BillOf(CalgaryChild child, DateOnly month, DateOnly madeOn)
    {
        var billing = Billings.FirstOrDefault(b => b.Child == child);
        // Everyone in daycare comes 100 hours a month or more, but for Diego, who comes two days a week.
        var fee = child.Room == HomeworkClub ? billing?.Fee : child == Diego ? PartTime : FullTime;
        if (fee is null)
        {
            return [];
        }
        var lines = new List<DemoLine> { new(BillLineKind.Care, billing?.OwnAmount ?? fee.Price, fee) };
        if (HotLunches.Contains(child))
        {
            lines.Add(new(BillLineKind.Service, HotLunch.Price, HotLunch, HotLunchId(child)));
        }
        if (child == Zainab && month < LastMonth(madeOn).AddMonths(ZainabSubsidyMonths))
        {
            lines.Add(new(BillLineKind.Subsidy, -ZainabSubsidy));
        }
        lines.AddRange(Trips(madeOn).Where(t => t.Child == child && t.BilledIn == month).Select(t => new DemoLine(BillLineKind.Charge, FieldTrip.Price, FieldTrip, Trip: t)));
        return lines;
    }

    /// <summary>The day a month's invoices went out: the last open day before the 25th of the month before.</summary>
    public static DateOnly IssuedOn(DateOnly month) => OpenBefore(month.AddMonths(-1).AddDays(24));

    /// <summary>The id of what a child's family was sent for a month.</summary>
    public static Guid InvoiceId(CalgaryChild child, DateOnly month) => DayId(8, month, child.Number, 0);

    /// <summary>The id of a line of it, by its position from 1.</summary>
    public static Guid InvoiceLineId(CalgaryChild child, DateOnly month, int position) => DayId(8, month, child.Number, position);

    /// <summary>What a family paid for a month.</summary>
    public sealed record DemoPayment(Guid Id, DateOnly PaidOn, PaymentMethod Method, decimal Amount, string? Reference);

    /// <summary>
    /// What a child's family paid for a month, on the day it was due or up to four days before: what they were
    /// billed, except for three families in the first month.
    /// </summary>
    /// <param name="madeOn">See <see cref="Trips"/>.</param>
    public static DemoPayment? PaymentOf(CalgaryChild child, DateOnly month, DateOnly madeOn)
    {
        var billed = BillOf(child, month, madeOn).Sum(l => l.Amount);
        var isFirst = month == LastMonth(madeOn).AddMonths(1);
        var paid = isFirst && child == Rowan ? 200
            : isFirst && child == Chiara ? 0
            : isFirst && child == Zainab ? billed + 10
            : billed;
        if (paid == 0)
        {
            return null;
        }
        var byCheque = child.Number % 6 == 0;
        return new DemoPayment(
            DayId(9, month, child.Number, 0), month.AddDays(-(child.Number % 5)), byCheque ? PaymentMethod.Cheque : PaymentMethod.ETransfer, paid,
            byCheque ? $"DEMO-{month.Month}{child.Number:D2}" : null);
    }
}
