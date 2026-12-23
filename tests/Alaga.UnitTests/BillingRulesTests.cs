using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, tasks 12 and 13: a centre's price list within the province's limits, and what each child's
/// family pays in a month.
/// </summary>
public class BillingRulesTests
{
    // A Tuesday.
    private static readonly DateOnly Today = new(2026, 12, 22);

    // It has 20 weekdays beside New Year's Day.
    private static readonly DateOnly January = new(2027, 1, 1);

    private static readonly DateTimeOffset Recorded = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private static readonly ParentFeeRule Limits = AlbertaFeeRules.Agreement2026;

    private static readonly FeeRow FullTime = Fee(FeeKind.FullTime, null, 326.25m);

    private static readonly FeeRow PartTime = Fee(FeeKind.PartTime, null, 230m);

    private static readonly FeeRow FewHours = Fee(FeeKind.UnderFiftyHours, null, 180m);

    private static readonly FeeRow AfterSchool = Fee(FeeKind.OutOfSchool, "After school", 410m);

    private static readonly FeeRow Preschool = Fee(FeeKind.Preschool, "Preschool, two mornings", 125m);

    private static readonly FeeRow HotLunch = Fee(FeeKind.Meals, "Hot lunch", 45m);

    private static readonly PayerRow Ana = new(Guid.NewGuid(), "Ana Santos", "ana@example.test", HasAccount: true, IsGuardian: true, MayNotPickUp: false, Recorded);

    private static readonly PriceList Prices = new([FullTime, PartTime, FewHours, AfterSchool, Preschool, HotLunch], Limits);

    private static FeeRow Fee(FeeKind kind, string? name, decimal amount, DateOnly? lastMonth = null, bool isEachTime = false) =>
        new(Guid.NewGuid(), kind, name, isEachTime, lastMonth, [Price(new(2026, 4, 1), amount)]);

    private static PriceRow Price(DateOnly startsOn, decimal amount, int minutes = 0) => new(startsOn, amount, Recorded.AddMinutes(minutes), "Olive Owner");

    /// <summary>A usual week with the same hours on each of these days.</summary>
    private static UsualWeekRow Week(int hours, params DayOfWeek[] days) =>
        new(Guid.NewGuid(), new DateOnly(2026, 9, 1), [.. days.Select(d => new ScheduleDay(d, new TimeOnly(8, 0), new TimeOnly(8 + hours, 0)))], Recorded, "Olive Owner");

    private static readonly DayOfWeek[] Weekdays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    private static BilledChild Child(CareProgram? program = CareProgram.DayCare, UsualWeekRow? week = null) =>
        new(Guid.NewGuid(), "Maya Santos", program, new DateOnly(2025, 9, 2), null, week is null ? [Week(9, Weekdays)] : [week], null, Ana, [], []);

    private static BillingRow Billing(Guid? fee = null, decimal? own = null, bool noInvoice = false, string? reason = null, Guid? payer = null, DateOnly? startsOn = null, int minutes = 0) =>
        new(Guid.NewGuid(), startsOn ?? new DateOnly(2026, 9, 1), payer, fee, own, noInvoice, reason, null, Recorded.AddMinutes(minutes), "Olive Owner");

    private static ServiceRow Service(FeeRow fee, DateOnly first, DateOnly? last = null) =>
        new(Guid.NewGuid(), fee.Id, first, last, "Ana Santos", Today, Recorded, "Olive Owner");

    private static SubsidyRow Subsidy(decimal amount, DateOnly? first = null, DateOnly? last = null) =>
        new(Guid.NewGuid(), first ?? January, last ?? new DateOnly(2027, 12, 1), amount, null, Recorded, "Olive Owner");

    private static string[] Lines(ChildBill bill) => [.. bill.Lines.Select(l => $"{l.Text}: {Money.Format(l.Amount)}")];

    // The province's limits and the price list.

    [Fact]
    public void AlbertasLimits_AreThoseOfTheFundingGuide_UntilMarch31()
    {
        Assert.Equal((326.25m, 230m, 100m), (Limits.FullTimeLimit, Limits.PartTimeLimit, Limits.PreschoolReduction));
        Assert.Equal((326.25m, 230m, null), (Prices.LimitOf(FeeKind.FullTime), Prices.LimitOf(FeeKind.PartTime), Prices.LimitOf(FeeKind.UnderFiftyHours)));
        Assert.Null(Prices.LimitOf(FeeKind.OutOfSchool));
        // A centre without the grant isn't bound by them.
        Assert.Null((Prices with { Rule = null }).LimitOf(FeeKind.FullTime));
        Assert.True(PriceList.IsKnown(Limits, new DateOnly(2027, 3, 1)));
        Assert.False(PriceList.IsKnown(Limits, new DateOnly(2027, 4, 1)));
    }

    [Fact]
    public void APrice_AppliesFromItsMonth_AndTheLastRecordedForAMonthStands()
    {
        var lunch = HotLunch with { Prices = [Price(new(2026, 9, 1), 45), Price(new(2027, 1, 1), 48), Price(new(2027, 1, 1), 47, minutes: 5), Price(new(2027, 6, 1), 50)] };

        Assert.Null(lunch.PriceIn(new DateOnly(2026, 8, 1)));
        Assert.Equal(45m, lunch.PriceIn(new DateOnly(2026, 12, 1))!.Amount);
        Assert.Equal(47m, lunch.PriceIn(January)!.Amount);
        Assert.Equal(47m, lunch.PriceIn(new DateOnly(2027, 5, 1))!.Amount);
        Assert.Equal(new DateOnly(2027, 6, 1), lunch.PriceAfter(January)!.StartsOn);
        Assert.Null(lunch.PriceAfter(new DateOnly(2027, 6, 1)));
    }

    [Theory]
    [InlineData("326.25", null)]
    [InlineData("0", null)]
    [InlineData("326.26", "The province's limit is $326.25 a month.")]
    [InlineData("-1", "Enter the amount.")]
    [InlineData("5000.01", "Check the amount: it is over $5,000.00.")]
    [InlineData("300.005", "Enter the amount in dollars and cents.")]
    [InlineData("three", "Enter the amount.")]
    public void AFullTimePrice_IsAtMostTheProvincesLimit(string typed, string? problem)
    {
        var problems = FeeRules.CheckPrice(new PriceInput(Money.Parse(typed), January), Prices.LimitOf(FeeKind.FullTime), Today);

        Assert.Equal(problem is null ? [] : [problem], problems);
    }

    [Fact]
    public void APrice_StartsBetweenLastMonth_AndAYearAhead()
    {
        IReadOnlyList<string> From(DateOnly? month) => FeeRules.CheckPrice(new PriceInput(200, month), null, Today);

        Assert.Empty(From(new DateOnly(2026, 11, 1)));
        Assert.Empty(From(new DateOnly(2027, 12, 1)));
        Assert.Equal(["Choose the month it starts."], From(new DateOnly(2026, 10, 1)));
        Assert.Equal(["Choose the month it starts."], From(new DateOnly(2028, 1, 1)));
        // Prices are by the month.
        Assert.Equal(["Choose the month it starts."], From(new DateOnly(2027, 1, 15)));
        Assert.Equal(["Enter the amount.", "Choose the month it starts."], FeeRules.CheckPrice(new PriceInput(null, null), null, Today));
    }

    [Fact]
    public void AFeeToAdd_NeedsAKindANewNameAndAPrice()
    {
        IReadOnlyList<string> Check(FeeKind? kind, string? name) => FeeRules.CheckFee(new FeeInput(kind, name, false, new PriceInput(45, January)), ["Hot lunch"], Today);

        Assert.Empty(Check(FeeKind.Meals, "Snacks"));
        // Care of the centre's own can cost what it costs.
        Assert.Empty(FeeRules.CheckFee(new FeeInput(FeeKind.OutOfSchool, "Before and after school", false, new PriceInput(900, January)), [], Today));
        Assert.Equal(["Choose what it is for.", "Enter a name for it, as families will read it."], Check(null, " "));
        // Daycare's three fees are on every list already.
        Assert.Equal(["Choose what it is for."], Check(FeeKind.FullTime, "Full days"));
        Assert.Equal(["hot lunch is on the price list already."], Check(FeeKind.Meals, "hot lunch "));
        Assert.Equal(["The name can't be longer than 100 characters."], Check(FeeKind.Meals, new string('a', 101)));
    }

    [Fact]
    public void AMonthsInvoices_ArePreparedFromThe20thOfTheMonthBefore()
    {
        Assert.Equal(new DateOnly(2026, 12, 1), BillingCalendar.DefaultMonth(new DateOnly(2026, 12, 19)));
        Assert.Equal(January, BillingCalendar.DefaultMonth(new DateOnly(2026, 12, 20)));
        var months = BillingCalendar.MonthsToOpen(Today);
        Assert.Equal((new DateOnly(2027, 2, 1), new DateOnly(2025, 12, 1)), (months[0], months[^1]));
        Assert.Equal("2027-01", BillingCalendar.Text(January));
        Assert.Equal(January, BillingCalendar.Parse("2027-01"));
        Assert.Null(BillingCalendar.Parse("2027-13"));
        Assert.Null(BillingCalendar.Parse(null));
    }

    [Fact]
    public void Money_ReadsInBothLanguages()
    {
        Assert.Equal(("$1,250.00", "-$100.00", "$0.00"), Languages.In(Languages.English, () => (Money.Format(1250), Money.Format(-100), Money.Format(0))));
        var (thousand, minus) = Languages.In(Languages.French, () => (Money.Format(1250), Money.Format(-100)));
        Assert.Equal("1 250,00 $", thousand.Replace('\u00a0', ' ').Replace('\u202f', ' '));
        Assert.Equal("-100,00 $", minus);
        Assert.Equal("326.25", Languages.In(Languages.French, () => Money.Field(326.25m)));
    }

    // A child's bill.

    [Fact]
    public void ADaycareChildsFee_FollowsTheirUsualHoursThatMonth()
    {
        // 20 days of 9 hours; 20 of 4; 4 Mondays of 9.
        var fullTime = ChildBills.Make(Child(), Prices, January);
        var partTime = ChildBills.Make(Child(week: Week(4, Weekdays)), Prices, January);
        var few = ChildBills.Make(Child(week: Week(9, DayOfWeek.Monday)), Prices, January);

        Assert.Equal((180 * 60, 80 * 60, 36 * 60), (fullTime.UsualMinutes, partTime.UsualMinutes, few.UsualMinutes));
        Assert.Equal(["Full time: 100 hours a month or more: $326.25"], Lines(fullTime));
        Assert.Equal(["Part time: 50 to 99 hours a month: $230.00"], Lines(partTime));
        Assert.Equal(["Under 50 hours a month: $180.00"], Lines(few));
        Assert.Equal((326.25m, "Ana Santos"), (fullTime.Total, fullTime.Payer!.Name));
        Assert.All([fullTime, partTime, few], b => Assert.Empty(b.Problems.Concat(b.Notes)));
    }

    [Fact]
    public void AFirstOrLastMonth_IsBilledByTheHoursOfThoseDays()
    {
        // Monday, January 18 to the end: 10 days of 9 hours. Until Thursday, January 7: 4 days.
        var started = ChildBills.Make(Child() with { FirstDay = new DateOnly(2027, 1, 18) }, Prices, January);
        var leaving = ChildBills.Make(Child() with { LastDay = new DateOnly(2027, 1, 7) }, Prices, January);

        Assert.Equal((90 * 60, 230m), (started.UsualMinutes, started.Total));
        Assert.Equal(["Starts on January 18, 2027: the fee follows the hours from that day, 90.00 h."], started.Notes);
        Assert.Equal((36 * 60, 180m), (leaving.UsualMinutes, leaving.Total));
        Assert.Equal(["Leaves on January 7, 2027: the fee follows the hours until that day, 36.00 h."], leaving.Notes);
    }

    [Fact]
    public void WhenAHolidayDecidesTheFee_TheBillSaysSo()
    {
        // Fridays of 10 hours in January 2027: four, or five with New Year's Day.
        var bill = ChildBills.Make(Child(week: Week(10, DayOfWeek.Friday)), Prices, January);

        Assert.Equal(180m, bill.Total);
        Assert.Equal(["Their usual hours come to 40.00 h without the time the centre is closed, general holidays included, and 50.00 h with it. This is the fee without it: charge by the same hours as on the monthly claim."], bill.Notes);
    }

    [Fact]
    public void ADayTheCentreIsClosed_LeavesTheHours_AsOnTheClaim()
    {
        // Gaps in the plan, task 7. 20 weekdays of 5 hours are 100, without New Year's Day.
        var room = Guid.NewGuid();
        CentreCalendar Closed(bool isUnplanned = false, params Guid[] rooms) =>
            new([new(Guid.NewGuid(), CalendarKind.Closed, new(2027, 1, 15), new(2027, 1, 15), "Staff training", RoomIds: rooms, IsUnplanned: isUnplanned)]);
        ChildBill With(CentreCalendar? calendar) => ChildBills.Make(Child(week: Week(5, Weekdays)) with { Calendar = calendar, RoomId = room }, Prices, January);

        Assert.Equal((100 * 60, 326.25m), (With(null).UsualMinutes, With(null).Total));
        var trained = With(Closed());
        Assert.Equal((95 * 60, 230m), (trained.UsualMinutes, trained.Total));
        Assert.Equal(["Their usual hours come to 95.00 h without the time the centre is closed, general holidays included, and 105.00 h with it. This is the fee without it: charge by the same hours as on the monthly claim."], trained.Notes);
        Assert.Equal(95 * 60, With(Closed(rooms: room)).UsualMinutes);
        // Another room's, and a closing nobody saw coming, change nothing.
        Assert.Equal(100 * 60, With(Closed(rooms: Guid.NewGuid())).UsualMinutes);
        Assert.Equal(100 * 60, With(Closed(isUnplanned: true)).UsualMinutes);
    }

    [Fact]
    public void WithNoUsualWeek_TheFeeIsUnknown_UntilOneIsChosen()
    {
        var child = Child() with { Weeks = [] };

        var unknown = ChildBills.Make(child, Prices, January);
        Assert.Equal(["No usual week on file, so Alaga can't tell their fee. Record it on the child's page, or choose the fee."], unknown.Problems);
        Assert.Empty(unknown.Lines);

        var chosen = ChildBills.Make(child with { Billing = Billing(fee: PartTime.Id) }, Prices, January);
        Assert.Equal(230m, chosen.Total);
        Assert.Empty(chosen.Problems);
    }

    [Fact]
    public void AFeeChosenByHand_IsComparedWithTheUsualWeek()
    {
        // 80 hours in the month, on the full-time fee: more than the province lets them pay.
        var bill = ChildBills.Make(Child(week: Week(4, Weekdays)) with { Billing = Billing(fee: FullTime.Id) }, Prices, January);

        Assert.Equal(326.25m, bill.Total);
        Assert.Equal(["Their usual week comes to 80.00 h in this month, not the hours of the fee chosen for them. For those hours, the province's limit is $230.00."], bill.Notes);
    }

    [Fact]
    public void OutOfSchoolCare_UsesTheOnlyFee_OrAsksWhich()
    {
        var child = Child(CareProgram.OutOfSchoolCare);
        Assert.Equal(["After school: $410.00"], Lines(ChildBills.Make(child, Prices, January)));

        var both = Prices with { Fees = [.. Prices.Fees, Fee(FeeKind.OutOfSchool, "Before school", 210)] };
        Assert.Equal(["The price list has several fees for: Out-of-school care. Choose theirs."], ChildBills.Make(child, both, January).Problems);
        Assert.Equal(410m, ChildBills.Make(child with { Billing = Billing(fee: AfterSchool.Id) }, both, January).Total);

        var none = Prices with { Fees = [FullTime] };
        Assert.Equal(["The price list has no fee for: Out-of-school care."], ChildBills.Make(child, none, January).Problems);
        Assert.Equal(["They have no room, so Alaga can't tell their fee. Choose it."], ChildBills.Make(Child(program: null), Prices, January).Problems);
    }

    [Theory]
    // The funding guide's own two examples.
    [InlineData(80, 80, 0)]
    [InlineData(125, 100, 25)]
    [InlineData(0, 0, 0)]
    public void ThePreschoolGrant_TakesUpTo100OffTheFee(double fee, double grant, double pays)
    {
        var prices = Prices with { Fees = [Fee(FeeKind.Preschool, "Two mornings", (decimal)fee)] };

        var bill = ChildBills.Make(Child(CareProgram.PreschoolCare), prices, January);

        Assert.Equal((decimal)pays, bill.Total);
        Assert.Equal(-(decimal)grant, bill.Lines.Where(l => l.Kind == BillLineKind.Grant).Sum(l => l.Amount));
        // Without the grant, the family pays the whole fee.
        Assert.Equal((decimal)fee, ChildBills.Make(Child(CareProgram.PreschoolCare), prices with { Rule = null }, January).Total);
    }

    [Fact]
    public void APreschoolsExtras_CountInTheFeeTheGrantReduces()
    {
        // "Inclusive of all supplementary fees": $50 and a $45 lunch are a fee of $95.
        var preschool = Fee(FeeKind.Preschool, "One morning", 50);
        var child = Child(CareProgram.PreschoolCare) with { Services = [Service(HotLunch, January)] };

        var bill = ChildBills.Make(child, Prices with { Fees = [preschool, HotLunch] }, January);

        Assert.Equal(["One morning: $50.00", "Hot lunch: $45.00", "Paid by the province: Affordability Grant: -$95.00"], Lines(bill));
        Assert.Equal(0m, bill.Total);
    }

    [Fact]
    public void ASubsidy_ComesOffOutOfSchoolCare_AndNothingElse()
    {
        var child = Child(CareProgram.OutOfSchoolCare) with { Services = [Service(HotLunch, January)] };

        var bill = ChildBills.Make(child with { Subsidies = [Subsidy(366)] }, Prices, January);
        Assert.Equal(["After school: $410.00", "Hot lunch: $45.00", "Paid by the province: Child Care Subsidy: -$366.00"], Lines(bill));
        Assert.Equal(89m, bill.Total);

        // More than the fee: the lunch is still the family's.
        var more = ChildBills.Make(child with { Subsidies = [Subsidy(644)] }, Prices, January);
        Assert.Equal(45m, more.Total);
        Assert.Equal(["Their subsidy of $644.00 is more than the fee, so only the fee comes off."], more.Notes);

        // Outside its months it doesn't count, and never for daycare.
        Assert.Equal(455m, ChildBills.Make(child with { Subsidies = [Subsidy(366, new(2027, 2, 1))] }, Prices, January).Total);
        var daycare = ChildBills.Make(Child() with { Subsidies = [Subsidy(366)] }, Prices, January);
        Assert.Equal(326.25m, daycare.Total);
        Assert.Equal(["Their subsidy isn't taken off: the province pays it for out-of-school care only."], daycare.Notes);
    }

    [Fact]
    public void OnlyAServiceTheFamilyChose_IsCharged_OnItsOwnLine()
    {
        var bus = Fee(FeeKind.Transportation, "School bus", 60, lastMonth: new DateOnly(2026, 12, 1));
        var prices = Prices with { Fees = [.. Prices.Fees, bus] };

        Assert.Equal(326.25m, ChildBills.Make(Child(), prices, January).Total);

        var child = Child() with { Services = [Service(HotLunch, new(2026, 12, 1), new(2027, 1, 1)), Service(bus, new(2026, 12, 1))] };
        Assert.Equal(["Full time: 100 hours a month or more: $326.25", "Hot lunch: $45.00", "School bus: $60.00"], Lines(ChildBills.Make(child, prices, new(2026, 12, 1))));
        // The bus isn't offered after December, and the lunch was stopped after January.
        Assert.Equal(["Full time: 100 hours a month or more: $326.25", "Hot lunch: $45.00"], Lines(ChildBills.Make(child, prices, January)));
        Assert.Equal(326.25m, ChildBills.Make(child, prices, new(2027, 2, 1)).Total);
        // Stopped before it began: never charged.
        Assert.Equal(326.25m, ChildBills.Make(Child() with { Services = [Service(HotLunch, January, new(2026, 12, 1))] }, prices, January).Total);
    }

    [Fact]
    public void AnAmountOfTheirOwn_StandsForThePrice_WithinTheLimit()
    {
        var discount = ChildBills.Make(Child() with { Billing = Billing(own: 150, reason: "Staff discount") }, Prices, January);
        Assert.Equal(["Full time: 100 hours a month or more: $150.00"], Lines(discount));

        // It was fine for the full-time fee; now the usual week is part time.
        var over = ChildBills.Make(Child(week: Week(4, Weekdays)) with { Billing = Billing(own: 300, reason: "Agreed") }, Prices, January);
        Assert.Equal(["$300.00 is over the province's limit of $230.00 a month for: Part time: 50 to 99 hours a month."], over.Problems);
        Assert.Empty(over.Lines);
    }

    [Fact]
    public void AMonthWithoutAPrice_CantBeBilled()
    {
        var bill = ChildBills.Make(Child() with { Services = [Service(HotLunch, new(2026, 3, 1))] }, Prices, new DateOnly(2026, 3, 1));

        Assert.Equal(["No price for Full time: 100 hours a month or more in March 2026.", "No price for Hot lunch in March 2026."], bill.Problems);
        Assert.Empty(bill.Lines);
        // A fee that is no longer offered has to be chosen again.
        var ended = Fee(FeeKind.OutOfSchool, "Summer camp", 600, lastMonth: new DateOnly(2026, 8, 1));
        Assert.Equal(["The fee chosen for them isn't offered any more. Choose another."],
            ChildBills.Make(Child(CareProgram.OutOfSchoolCare) with { Billing = Billing(fee: ended.Id) }, Prices with { Fees = [.. Prices.Fees, ended] }, January).Problems);
    }

    [Fact]
    public void AChildWithNoInvoice_OrNotHere_HasNoBill()
    {
        var foster = ChildBills.Make(Child() with { Billing = Billing(noInvoice: true, reason: "Foster care: another ministry pays"), Weeks = [], Payer = null }, Prices, January);
        Assert.Equal(("Foster care: another ministry pays", 0), (foster.WhyNoInvoice, foster.Lines.Count));
        Assert.Empty(foster.Problems);

        var gone = ChildBills.Make(Child() with { IsHere = false }, Prices, January);
        Assert.Equal("Not at this centre in January 2027.", gone.WhyNoInvoice);
    }

    // Who pays.

    [Fact]
    public void TheInvoice_GoesToAGuardianWithAnAccount_ThenAnEmail_ThenTheFirstOnFile()
    {
        PayerRow Person(string name, string? email, bool account, int day, bool guardian = true, bool barred = false) =>
            new(Guid.NewGuid(), name, email, account, guardian, barred, Recorded.AddDays(day));
        var (account, email, first, second) = (Person("Diego Santos", "d@example.test", true, 9), Person("Beatriz Lima", "b@example.test", false, 5), Person("Zoe Ortiz", null, false, 1), Person("Al Ortiz", null, false, 2));
        var barred = Person("Rui Santos", "r@example.test", true, 0, barred: true);
        var grandmother = Person("Rosa Santos", "rosa@example.test", true, 0, guardian: false);

        Assert.Equal(account, ChildBills.DefaultPayer([barred, grandmother, second, first, email, account]));
        Assert.Equal(email, ChildBills.DefaultPayer([barred, grandmother, second, first, email]));
        Assert.Equal(first, ChildBills.DefaultPayer([barred, grandmother, second, first]));
        Assert.Null(ChildBills.DefaultPayer([barred, grandmother]));

        Assert.Equal(["No parent or guardian on file to send it to."], ChildBills.Make(Child() with { Payer = null }, Prices, January).Problems);
        Assert.Equal(["Whoever paid for them was taken off their record. Choose who pays."],
            ChildBills.Make(Child() with { Payer = null, Billing = Billing(payer: Guid.NewGuid()) }, Prices, January).Problems);
    }

    [Fact]
    public void TheLatestBillingThatHasStarted_Applies()
    {
        var september = Billing(startsOn: new(2026, 9, 1));
        var corrected = Billing(own: 200, reason: "Staff", startsOn: new(2026, 9, 1), minutes: 5);
        var march = Billing(startsOn: new(2027, 3, 1), minutes: -60);
        BillingRow[] rows = [september, corrected, march];

        Assert.Null(ChildBills.InForce(rows, new DateOnly(2026, 8, 1)));
        Assert.Equal(corrected, ChildBills.InForce(rows, January));
        Assert.Equal(march, ChildBills.InForce(rows, new DateOnly(2027, 4, 1)));
    }

    // What can be recorded.

    [Fact]
    public void HowAChildIsBilled_NeedsAMonth_APersonOnTheirRecord_AndAReasonForLess()
    {
        IReadOnlyList<string> Check(BillingInput input, decimal? limit = 326.25m) => ChildBillingRules.Check(input, [Ana], Prices, limit, Today);
        var usual = new BillingInput(January, null, null, null, false, null, null);

        Assert.Empty(Check(usual));
        Assert.Empty(Check(usual with { PayerContactId = Ana.ContactId, FeeId = PartTime.Id, OwnAmount = 150, Reason = "Staff discount", LastDay = new DateOnly(2027, 6, 30) }));
        Assert.Empty(Check(usual with { NoInvoice = true, Reason = "Foster care" }));
        Assert.Equal(["Choose the month it starts."], Check(usual with { StartsOn = null }));
        Assert.Equal(["Choose who pays from the people on the child's record."], Check(usual with { PayerContactId = Guid.NewGuid() }));
        // A service is no monthly fee.
        Assert.Equal(["Choose a fee that is on the price list then."], Check(usual with { FeeId = HotLunch.Id }));
        Assert.Equal(["The province's limit is $326.25 a month."], Check(usual with { OwnAmount = 330, Reason = "Extra care" }));
        Assert.Empty(Check(usual with { OwnAmount = 330, Reason = "Own fee" }, limit: null));
        Assert.Equal(["Enter why they pay another amount."], Check(usual with { OwnAmount = 0, Reason = " " }));
        Assert.Equal(["Enter why there is no invoice."], Check(usual with { NoInvoice = true }));
        Assert.Equal(["Keep the reason to 300 characters."], Check(usual with { NoInvoice = true, Reason = new string('a', 301) }));
        Assert.Equal(["The last day is before January 2027, the month this starts."], Check(usual with { LastDay = new DateOnly(2026, 12, 31) }));
    }

    [Fact]
    public void AService_NeedsAParentWhoAgreed_AndIsChosenOnceAtATime()
    {
        var trip = Fee(FeeKind.FieldTrips, "Zoo", 20, isEachTime: true);
        var grandmother = new PayerRow(Guid.NewGuid(), "Rosa Santos", null, false, IsGuardian: false, false, Recorded);
        var prices = Prices with { Fees = [.. Prices.Fees, trip] };
        IReadOnlyList<string> Check(ServiceInput input, params ServiceRow[] chosen) => ChildBillingRules.Check(input, [Ana, grandmother], prices, chosen, Today);
        var lunch = new ServiceInput(HotLunch.Id, January, Ana.ContactId, Today);

        Assert.Empty(Check(lunch));
        Assert.Equal(["They have Hot lunch already."], Check(lunch, Service(HotLunch, new(2026, 9, 1))));
        Assert.Equal(["They have Hot lunch until January 2027 already."], Check(lunch, Service(HotLunch, new(2026, 9, 1), January)));
        Assert.Empty(Check(lunch, Service(HotLunch, new(2026, 9, 1), new(2026, 12, 1))));
        // A trip is charged each time, and care isn't a service.
        Assert.Equal(["Choose the service."], Check(lunch with { FeeId = trip.Id }));
        Assert.Equal(["Choose the service."], Check(lunch with { FeeId = FullTime.Id }));
        Assert.Equal(["Choose the parent or guardian who agreed to it."], Check(lunch with { AgreedByContactId = grandmother.ContactId }));
        Assert.Equal(["Enter the day they agreed, today or earlier."], Check(lunch with { AgreedOn = Today.AddDays(1) }));
        Assert.Equal(["Choose the service.", "Choose the first month it is charged.", "Choose the parent or guardian who agreed to it.", "Enter the day they agreed, today or earlier."],
            Check(new ServiceInput(null, null, null, null)));

        // Stopped with last month at the earliest, or never charged when it hasn't begun.
        Assert.Equal(new DateOnly(2026, 11, 1), ChildBillingRules.MonthsToStop(Service(HotLunch, new(2026, 9, 1)), Today)[0]);
        Assert.Equal(new DateOnly(2026, 12, 1), ChildBillingRules.MonthsToStop(Service(HotLunch, January), Today)[0]);
    }

    [Fact]
    public void ASubsidy_IsForUpTo12Months_WithNoneTwice()
    {
        IReadOnlyList<string> Check(SubsidyInput input, params SubsidyRow[] recorded) => ChildBillingRules.Check(input, recorded, Today);
        var approval = new SubsidyInput(January, new DateOnly(2027, 12, 1), 366, " CC-204 ");

        Assert.Empty(Check(approval));
        // July and August have another amount for grades 1 to 6.
        Assert.Empty(Check(new SubsidyInput(new(2027, 7, 1), new(2027, 8, 1), 644, null), Subsidy(366, January, new(2027, 6, 1)), Subsidy(366, new(2027, 9, 1), new(2027, 12, 1))));
        Assert.Equal(["There is a subsidy on file for January 2027 to June 2027. Take it back first, or change the months."],
            Check(approval with { FirstMonth = new(2027, 6, 1) }, Subsidy(366, January, new(2027, 6, 1))));
        Assert.Equal(["The last month is before the first."], Check(approval with { LastMonth = new(2026, 12, 1) }));
        Assert.Equal(["The province approves up to 12 months at a time. Check the months."], Check(approval with { FirstMonth = new(2026, 12, 1) }));
        Assert.Equal(["Choose the first and the last month on the approval letter.", "Enter the amount."], Check(new SubsidyInput(null, null, null, null)));
        Assert.Equal(["Enter the amount."], Check(approval with { Amount = 0 }));
        Assert.Equal(["Keep the number to 100 characters."], Check(approval with { Reference = new string('1', 101) }));
    }

    // The audit log's sentences.

    [Fact]
    public void TheAuditLog_SaysWhatChanged_OnThePriceListAndInAChildsBilling()
    {
        static (string, IReadOnlyList<string>) Say(string type, AuditAction action, string changes, string? name) => AuditWords.Describe(type, action, changes, name);
        void Is(string summary, string[] details, (string Summary, IReadOnlyList<string> Details) said)
        {
            Assert.Equal(summary, said.Summary);
            Assert.Equal(details, said.Details);
        }

        Is("Added to the price list: Zoo trip", ["Kind: Field trips", "Charged each time"],
            Say("CentreFee", AuditAction.Added, """{"Kind":{"new":"FieldTrips"},"Name":{"new":"Zoo trip"},"IsEachTime":{"new":true},"LastMonth":{"new":null}}""", "Zoo trip"));
        Is("Added to the price list: Full time: 100 hours a month or more", [],
            Say("CentreFee", AuditAction.Added, """{"Kind":{"new":"FullTime"},"Name":{"new":null},"IsEachTime":{"new":false}}""", "Full time: 100 hours a month or more"));
        Is("Ended on the price list: Hot lunch", ["Last month: January 2027"],
            Say("CentreFee", AuditAction.Modified, """{"LastMonth":{"old":null,"new":"2027-01-01"}}""", "Hot lunch"));
        Is("Back on the price list: Hot lunch", [], Say("CentreFee", AuditAction.Modified, """{"LastMonth":{"old":"2027-01-01","new":null}}""", "Hot lunch"));
        Is("Price recorded: Hot lunch", ["$45.00 from January 2027"], Say("FeePrice", AuditAction.Added, """{"Amount":{"new":45.00},"StartsOn":{"new":"2027-01-01"}}""", "Hot lunch"));

        Is("Billing recorded: Maya Santos", ["From: January 2027", "Paid by: Ana Santos", "Fee: After school", "Pays another amount than the price list's", "Reason: Staff discount", "Last day: June 30, 2027"],
            Say("ChildBilling", AuditAction.Added, """{"StartsOn":{"new":"2027-01-01"},"OwnAmount":{"new":150.00},"NoInvoice":{"new":false},"Reason":{"new":"Staff discount"},"LastDay":{"new":"2027-06-30"}}""", "Maya Santos|Ana Santos|After school"));
        Is("Billing recorded: Maya Santos", ["From: January 2027", "No invoice", "Reason: Foster care"],
            Say("ChildBilling", AuditAction.Added, """{"StartsOn":{"new":"2027-01-01"},"NoInvoice":{"new":true},"Reason":{"new":"Foster care"}}""", "Maya Santos||"));
        Is("Optional service chosen: Maya Santos", ["Hot lunch", "From: January 2027", "Agreed to by Ana Santos on December 22, 2026"],
            Say("ServiceChoice", AuditAction.Added, """{"FirstMonth":{"new":"2027-01-01"},"AgreedByName":{"new":"Ana Santos"},"AgreedOn":{"new":"2026-12-22"}}""", "Maya Santos|Hot lunch"));
        Is("Optional service stopped: Maya Santos", ["Hot lunch", "Last month: March 2027"],
            Say("ServiceChoice", AuditAction.Modified, """{"LastMonth":{"old":null,"new":"2027-03-01"}}""", "Maya Santos|Hot lunch"));
        Is("Subsidy recorded: Leo Okafor", ["For: January 2027 to December 2027", "Number: CC-204"],
            Say("ChildSubsidy", AuditAction.Added, """{"Amount":{"new":366.00},"FirstMonth":{"new":"2027-01-01"},"LastMonth":{"new":"2027-12-01"},"Reference":{"new":"CC-204"}}""", "Leo Okafor"));
        Is("Subsidy taken back: Leo Okafor", [], Say("ChildSubsidy", AuditAction.Modified, """{"TakenBackByName":{"old":null,"new":"Olive"}}""", "Leo Okafor"));
        Assert.Equal(["No agreement for the province's grant: no → yes"],
            Say("Centre", AuditAction.Modified, """{"HasNoGrant":{"old":false,"new":true}}""", "Alaga Beltline").Item2);
    }
}
