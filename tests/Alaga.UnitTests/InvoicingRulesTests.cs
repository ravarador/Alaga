using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Localization;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 14: the invoices of a month, the one-time charges on them, and what an invoice says
/// as a PDF and as an email.
/// </summary>
public class InvoicingRulesTests
{
    // A Tuesday.
    private static readonly DateOnly Today = new(2026, 12, 22);

    private static readonly DateOnly January = new(2027, 1, 1);

    private static readonly DateTimeOffset Recorded = new(2026, 12, 1, 15, 0, 0, TimeSpan.Zero);

    private static readonly Guid Centre = Guid.NewGuid();

    private static readonly FeeRow FullTime = Fee(FeeKind.FullTime, null, 326.25m);

    private static readonly FeeRow HotLunch = Fee(FeeKind.Meals, "Hot lunch", 45m);

    private static readonly FeeRow ZooTrip = Fee(FeeKind.FieldTrips, "Zoo trip", 25m, isEachTime: true);

    private static readonly PriceList Prices = new([FullTime, HotLunch, ZooTrip], AlbertaFeeRules.Agreement2026);

    private static readonly PayerRow Ana = Person("Ana Santos", "ana@example.test");

    private static readonly PayerRow Ravi = Person("Ravi Patel", null);

    private static FeeRow Fee(FeeKind kind, string? name, decimal amount, bool isEachTime = false) =>
        new(Guid.NewGuid(), kind, name, isEachTime, null, [new PriceRow(new DateOnly(2026, 4, 1), amount, Recorded, "Olive Owner")]);

    private static PayerRow Person(string name, string? email) => new(Guid.NewGuid(), name, email, HasAccount: false, IsGuardian: true, MayNotPickUp: false, Recorded);

    private static BillLine Care(decimal amount = 326.25m) => new(BillLineKind.Care, amount, FeeKind.FullTime);

    private static BillLine Lunch(Guid choiceId, decimal amount = 45m) => new(BillLineKind.Service, amount, FeeKind.Meals, "Hot lunch", choiceId);

    private static ChildBill Bill(string name, PayerRow? payer, params BillLine[] lines) =>
        new(Guid.NewGuid(), name, CareProgram.DayCare, 9000, FullTime, lines, payer, null, [], []);

    private static ChargeRow Charge(ChildBill bill, ChargeKind kind, DateOnly on, decimal amount, string? note = null, int minutes = 0) =>
        new(Guid.NewGuid(), bill.ChildId, kind, kind == ChargeKind.Service ? ZooTrip.Id : null, note, on, amount, null, null, Recorded.AddMinutes(minutes), "Olive Owner");

    private static (IReadOnlyList<InvoiceDraft> Drafts, IReadOnlyList<UnbilledChild> Unbilled) Make(
        IReadOnlyList<ChildBill> bills, IReadOnlyList<ChargeRow>? charges = null, IEnumerable<string?>? billed = null) =>
        InvoiceDrafts.Make(Centre, January, bills, charges ?? [], Prices, (billed ?? []).OfType<string>().ToHashSet());

    private static string[] Lines(InvoiceDraft draft) => [.. draft.Lines.Select(l => $"{l.ChildName}: {l.Line.Text}: {Money.Format(l.Line.Amount)}")];

    private static InvoiceRow Sent(InvoiceDraft draft, int number = 12, DateOnly? dueOn = null, string? howToPay = "E-transfer to pay@bowvalley.test\n12 River Road, Calgary") => new(
        Guid.NewGuid(), Centre, "Bow Valley Child Care", number, January, draft.Payer.ContactId, draft.Payer.Name, howToPay, Today, dueOn ?? January, draft.Total,
        new DateTimeOffset(2026, 12, 22, 17, 0, 0, TimeSpan.Zero), "Olive Owner", null, null, null, null, null, draft.Lines);

    // The month's invoices.

    [Fact]
    public void EachPersonWhoPays_GetsOneInvoice_WithAllTheirChildren()
    {
        var (maya, leo, zara) = (Bill("Maya Santos", Ana, Care(), Lunch(Guid.NewGuid())), Bill("Leo Santos", Ana, Care(230)), Bill("Zara Patel", Ravi, Care()));

        var (drafts, unbilled) = Make([leo, maya, zara]);

        Assert.Empty(unbilled);
        Assert.Equal(["Ana Santos", "Ravi Patel"], drafts.Select(d => d.Payer.Name));
        Assert.Equal(["Leo Santos: Full time: 100 hours a month or more: $230.00", "Maya Santos: Full time: 100 hours a month or more: $326.25", "Maya Santos: Hot lunch: $45.00"], Lines(drafts[0]));
        Assert.Equal((601.25m, 326.25m), (drafts[0].Total, drafts[1].Total));
    }

    [Fact]
    public void WhatWasBilled_IsNotBilledAgain_AndAServiceAddedLaterMakesAFurtherInvoice()
    {
        var maya = Bill("Maya Santos", Ana, Care());
        var first = Assert.Single(Make([maya]).Drafts);
        Assert.Empty(Make([maya], billed: first.Lines.Select(l => l.BilledFor)).Drafts);

        var lunch = maya with { Lines = [Care(), Lunch(Guid.NewGuid())] };
        var second = Assert.Single(Make([lunch], billed: first.Lines.Select(l => l.BilledFor)).Drafts);

        Assert.Equal(["Maya Santos: Hot lunch: $45.00"], Lines(second));
        // Another month, and another centre, bill their own care.
        var key = Assert.Single(first.Lines).BilledFor;
        Assert.Equal($"care:{Centre:N}:{maya.ChildId:N}:2027-01", key);
        Assert.NotEqual(key, InvoiceLineRow.KeyOf(Care(), Centre, maya.ChildId, January.AddMonths(1)));
        Assert.NotEqual(key, InvoiceLineRow.KeyOf(Care(), Guid.NewGuid(), maya.ChildId, January));
    }

    [Fact]
    public void EveryKindOfLine_HasItsOwnKey_ThatFitsTheColumn()
    {
        var childId = Guid.NewGuid();
        var charge = new BillLine(BillLineKind.Charge, 20, Charge: new OneTimeCharge(Guid.NewGuid(), ChargeKind.LatePickUp, null, January));
        BillLine[] lines = [Care(), new(BillLineKind.Grant, -100), new(BillLineKind.Subsidy, -300), Lunch(Guid.NewGuid()), Lunch(Guid.NewGuid()), charge];

        var keys = lines.Select(l => InvoiceLineRow.KeyOf(l, Centre, childId, January)).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.All(keys, k => Assert.InRange(k.Length, 1, InvoiceLine.MaxBilledForLength));
    }

    [Fact]
    public void AOneTimeCharge_GoesOnTheNextInvoice_AndOneForALaterMonthWaits()
    {
        var maya = Bill("Maya Santos", Ana, Care());
        ChargeRow[] charges =
        [
            Charge(maya, ChargeKind.Service, new DateOnly(2027, 1, 31), 25, "Calgary Zoo"),
            Charge(maya, ChargeKind.LatePickUp, new DateOnly(2026, 12, 11), 20),
            Charge(maya, ChargeKind.Credit, new DateOnly(2027, 1, 4), -50, "Closed on December 23"),
            Charge(maya, ChargeKind.Service, new DateOnly(2027, 2, 1), 25, "Skating"),
        ];

        var draft = Assert.Single(Make([maya], charges).Drafts);

        Assert.Equal(
        [
            "Maya Santos: Full time: 100 hours a month or more: $326.25", "Maya Santos: Late pick-up, December 11, 2026: $20.00",
            "Maya Santos: Credit: Closed on December 23, January 4, 2027: -$50.00", "Maya Santos: Zoo trip: Calgary Zoo, January 31, 2027: $25.00",
        ], Lines(draft));
        Assert.Equal(321.25m, draft.Total);
        // Once on an invoice that stands, it isn't billed again.
        Assert.Empty(Make([maya], charges, draft.Lines.Select(l => l.BilledFor)).Drafts);
    }

    [Fact]
    public void AChildWhoHasLeft_IsStillBilledForAChargeOfTheirs()
    {
        var gone = Bill("Leo Okafor", Ravi) with { IsHere = false, WhyNoInvoice = "Not at this centre in January 2027." };
        Assert.Empty(Make([gone]).Drafts);
        Assert.Empty(Make([gone]).Unbilled);

        var draft = Assert.Single(Make([gone], [Charge(gone, ChargeKind.Termination, new DateOnly(2026, 12, 18), 100)]).Drafts);

        Assert.Equal(["Leo Okafor: Leaving without notice, December 18, 2026: $100.00"], Lines(draft));
    }

    [Fact]
    public void AChildWhoCantBeBilled_IsListedWithTheReason_AndHoldsNobodyElseBack()
    {
        var unknown = Bill("Noah Lee", Ana) with { Problems = ["No usual week on file."] };
        var alone = Bill("Iris Moe", null, Care());
        var foster = Bill("Kai Fox", null) with { WhyNoInvoice = "Foster care: the province pays" };
        var maya = Bill("Maya Santos", Ana, Care());

        var (drafts, unbilled) = Make([unknown, alone, foster, maya], [Charge(foster, ChargeKind.LatePickUp, new DateOnly(2026, 12, 11), 20)]);

        Assert.Equal(["Maya Santos: Full time: 100 hours a month or more: $326.25"], Lines(Assert.Single(drafts)));
        Assert.Equal(
        [
            "Noah Lee: No usual week on file.", "Iris Moe: No parent or guardian on file to send it to.",
            "Kai Fox: There is a one-time charge for them, but no invoice goes out for them: Foster care: the province pays",
        ], unbilled.Select(u => $"{u.Name}: {string.Join(" ", u.Problems)}"));
        // With no charge, no invoice is what the centre asked for.
        Assert.Empty(Make([foster]).Unbilled);
    }

    [Fact]
    public void AfterTheMonthIsBilled_AProblemSinceDoesntHoldBackACharge()
    {
        var maya = Bill("Maya Santos", Ana, Care());
        var billed = Make([maya]).Drafts.Single().Lines.Select(l => l.BilledFor);
        var now = maya with { Problems = ["The fee chosen for them isn't offered any more. Choose another."] };

        var (drafts, unbilled) = Make([now], [Charge(maya, ChargeKind.LatePickUp, new DateOnly(2027, 1, 14), 20)], billed);

        Assert.Empty(unbilled);
        Assert.Equal(["Maya Santos: Late pick-up, January 14, 2027: $20.00"], Lines(Assert.Single(drafts)));
    }

    [Fact]
    public void AnInvoice_IsComparedWithWhatItWouldBeNow()
    {
        var choice = Guid.NewGuid();
        var maya = Bill("Maya Santos", Ana, Care(), Lunch(choice));
        var invoice = Sent(Assert.Single(Make([maya], [Charge(maya, ChargeKind.LatePickUp, Today, 20)]).Drafts));
        Assert.Equal(391.25m, invoice.Total);

        Assert.Null(InvoiceDrafts.TotalNow(invoice, [maya]));
        // Another fee, a service that was stopped, and a child whose bill can't be told.
        Assert.Equal(295m, InvoiceDrafts.TotalNow(invoice, [maya with { Lines = [Care(230), Lunch(choice)] }]));
        Assert.Equal(346.25m, InvoiceDrafts.TotalNow(invoice, [maya with { Lines = [Care()] }]));
        Assert.Null(InvoiceDrafts.TotalNow(invoice, [maya with { Lines = [], Problems = ["No usual week on file."] }]));
        // A service chosen since goes on an invoice of its own.
        Assert.Null(InvoiceDrafts.TotalNow(invoice, [maya with { Lines = [Care(), Lunch(choice), Lunch(Guid.NewGuid())] }]));
        Assert.Null(InvoiceDrafts.TotalNow(invoice with { CancelledAtUtc = Recorded }, []));
        // The child left before the month: only the charge is still due.
        Assert.Equal(20m, InvoiceDrafts.TotalNow(invoice, [maya with { Lines = [], IsHere = false, WhyNoInvoice = "Not at this centre in January 2027." }]));
    }

    [Fact]
    public void AnInvoice_IsDueOnThe1st_OrAWeekFromNowOnceThatHasPassed()
    {
        Assert.Equal(January, InvoiceRules.DefaultDueOn(January, Today));
        Assert.Equal(January, InvoiceRules.DefaultDueOn(January, January));
        Assert.Equal(new DateOnly(2026, 12, 29), InvoiceRules.DefaultDueOn(new DateOnly(2026, 12, 1), Today));

        Assert.Null(InvoiceRules.CheckDueOn(Today, Today));
        Assert.Null(InvoiceRules.CheckDueOn(new DateOnly(2027, 3, 24), Today));
        const string wrong = "Choose a day to pay by, from today to March 24, 2027.";
        Assert.Equal(wrong, InvoiceRules.CheckDueOn(null, Today));
        Assert.Equal(wrong, InvoiceRules.CheckDueOn(new DateOnly(2026, 12, 21), Today));
        Assert.Equal(wrong, InvoiceRules.CheckDueOn(new DateOnly(2027, 3, 25), Today));
    }

    // One-time charges.

    [Fact]
    public void ACharge_NeedsWhatItIsFor_ADay_AnAmount_AndAChild()
    {
        var maya = new ChargeableChild(Guid.NewGuid(), "Maya Santos", "Cubs", [Ana], Ana);
        IReadOnlyList<string> Check(ChargeKind? kind, DateOnly? on, decimal? amount, string? note = null, params ChargedChild[] children) =>
            ChargeRules.Check(new ChargeInput(kind, null, on, amount, note, null, children), [maya], Prices, [], Today);
        var forMaya = new ChargedChild(maya.Id, null);

        Assert.Empty(Check(ChargeKind.LatePickUp, Today, 20, null, forMaya));
        Assert.Empty(Check(ChargeKind.Deposit, new DateOnly(2027, 3, 22), 5000, "For September", forMaya));
        Assert.Equal(
            ["Choose what the charge is for.", "Choose the day it is for, from September 22, 2026 to March 22, 2027.", "Tick each child it is for."], Check(null, null, null));
        Assert.Equal(["Enter the amount."], Check(ChargeKind.LatePickUp, Today, 0, null, forMaya));
        Assert.Equal(["Enter the amount."], Check(ChargeKind.LatePickUp, Today, null, null, forMaya));
        Assert.Equal(["Check the amount: it is over $5,000.00."], Check(ChargeKind.LatePickUp, Today, 5000.01m, null, forMaya));
        Assert.Equal(["Enter the amount in dollars and cents."], Check(ChargeKind.LatePickUp, Today, 20.005m, null, forMaya));
        Assert.Equal(["Choose the day it is for, from September 22, 2026 to March 22, 2027."], Check(ChargeKind.LatePickUp, new DateOnly(2026, 9, 21), 20, null, forMaya));
        // A family reads why it gets money back.
        Assert.Equal(["Enter what the credit is for, as the family will read it."], Check(ChargeKind.Credit, Today, 20, " ", forMaya));
        Assert.Equal(["Keep the note to 100 characters."], Check(ChargeKind.Credit, Today, 20, new string('a', 101), forMaya));
        Assert.Equal(["That child wasn't found at this centre."], Check(ChargeKind.LatePickUp, Today, 20, null, new ChargedChild(Guid.NewGuid(), null)));
    }

    [Fact]
    public void AServiceEachTime_NeedsAParentOfEachChildWhoAgreed()
    {
        var (maya, zara) = (new ChargeableChild(Guid.NewGuid(), "Maya Santos", "Cubs", [Ana], Ana), new ChargeableChild(Guid.NewGuid(), "Zara Patel", "Cubs", [Ravi], Ravi));
        IReadOnlyList<string> Check(Guid? fee, DateOnly? agreedOn, params ChargedChild[] children) =>
            ChargeRules.Check(new ChargeInput(ChargeKind.Service, fee, new DateOnly(2027, 1, 14), null, null, agreedOn, children), [maya, zara], Prices, [], Today);

        Assert.Empty(Check(ZooTrip.Id, Today, new(maya.Id, Ana.ContactId), new(zara.Id, Ravi.ContactId)));
        Assert.Equal(["Choose the parent or guardian who agreed for Zara Patel."], Check(ZooTrip.Id, Today, new(maya.Id, Ana.ContactId), new(zara.Id, Ana.ContactId)));
        Assert.Equal(["Choose the parent or guardian who agreed for Maya Santos."], Check(ZooTrip.Id, Today, new ChargedChild(maya.Id, null)));
        Assert.Equal(["Enter the day they agreed, today or earlier."], Check(ZooTrip.Id, Today.AddDays(1), new ChargedChild(maya.Id, Ana.ContactId)));
        // A service by the month is chosen on the child's page.
        Assert.Equal(["Choose the service."], Check(HotLunch.Id, Today, new ChargedChild(maya.Id, Ana.ContactId)));
        Assert.Equal(["Choose the service."], Check(null, Today, new ChargedChild(maya.Id, Ana.ContactId)));

        var noPrice = ZooTrip with { Prices = [new PriceRow(new DateOnly(2027, 2, 1), 30, Recorded, "Olive Owner")] };
        Assert.Equal(["No price for Zoo trip in January 2027."], ChargeRules.Check(
            new ChargeInput(ChargeKind.Service, noPrice.Id, new DateOnly(2027, 1, 14), null, null, Today, [new(maya.Id, Ana.ContactId)]), [maya], new PriceList([noPrice], null), [], Today));
    }

    [Fact]
    public void TheSameChargeOnTheSameDay_IsRecordedOnce_ButTwoCreditsCanBothBeRight()
    {
        var maya = new ChargeableChild(Guid.NewGuid(), "Maya Santos", "Cubs", [Ana], Ana);
        ChargeRow On(ChargeKind kind, decimal amount) => new(Guid.NewGuid(), maya.Id, kind, null, "Sick week", Today, amount, null, null, Recorded, "Olive Owner");
        IReadOnlyList<string> Check(ChargeKind kind, DateOnly on) => ChargeRules.Check(
            new ChargeInput(kind, null, on, 20, "Sick week", null, [new(maya.Id, null)]), [maya], Prices, [On(ChargeKind.LatePickUp, 20), On(ChargeKind.Credit, -20)], Today);

        Assert.Equal(["Maya Santos has this charge for that day already."], Check(ChargeKind.LatePickUp, Today));
        Assert.Empty(Check(ChargeKind.LatePickUp, Today.AddDays(1)));
        Assert.Empty(Check(ChargeKind.LatePayment, Today));
        Assert.Empty(Check(ChargeKind.Credit, Today));
    }

    [Fact]
    public void EveryKindOfCharge_HasItsWords_InBothLanguages()
    {
        foreach (var kind in Enum.GetValues<ChargeKind>())
        {
            var (english, french) = (ChargeKinds.Describe(kind), Languages.In(Languages.French, () => ChargeKinds.Describe(kind)));
            Assert.NotEqual(kind == ChargeKind.Service ? "Service" : kind.ToString() + "?", english);
            Assert.NotEqual(english, french);
        }
        Assert.Equal(ChargeKind.Credit, ChargeKinds.Others[^1]);
        Assert.DoesNotContain(ChargeKind.Service, ChargeKinds.Others);
    }

    // What the family gets.

    private static string TextOf(IEnumerable<InvoicePdfMaker.Page> pages) => string.Join("\n", pages.SelectMany(p => p.Pieces).Select(p => p.Text));

    private static InvoiceRow MayasInvoice(DateOnly? dueOn = null)
    {
        var maya = Bill("Maya Santos", Ana, Care(), Lunch(Guid.NewGuid()));
        return Sent(Assert.Single(Make([maya, Bill("Leo Santos", Ana, Care(230))], [Charge(maya, ChargeKind.Credit, new DateOnly(2027, 1, 4), -50, "Closed on December 23")]).Drafts), dueOn: dueOn);
    }

    [Fact]
    public void ThePdf_SaysWhoPaysWhatByWhen_WithTheAmountsUnderOneAnother()
    {
        var invoice = MayasInvoice();

        var page = Assert.Single(InvoicePdfMaker.Pages([invoice]));

        Assert.Equal(
        [
            "Invoice 12", "Bow Valley Child Care", "For", "Ana Santos", "Month", "January 2027", "Date", "December 22, 2026", "Pay by", "January 1, 2027",
            "Maya Santos", "Full time: 100 hours a month or more", "$326.25", "Hot lunch", "$45.00", "Credit: Closed on December 23, January 4, 2027", "-$50.00",
            "Leo Santos", "Full time: 100 hours a month or more", "$230.00", "To pay", "$551.25", "E-transfer to pay@bowvalley.test", "12 River Road, Calgary",
            "Bow Valley Child Care, invoice 12, page 1 of 1",
        ], page.Pieces.Select(p => p.Text));
        var amounts = page.Pieces.Where(p => p.IsAmount).ToList();
        Assert.Equal(5, amounts.Count);
        Assert.All(amounts, a => Assert.Equal(amounts[0].X, a.X));

        using var document = PdfDocument.Open(InvoicePdfMaker.Make([invoice]));
        Assert.Equal("Invoice 12", document.Information.Title);
        var drawn = string.Join(" ", document.GetPage(1).GetWords().Select(w => w.Text));
        Assert.Contains("Leo Santos Full time: 100 hours a month or more $230.00 To pay $551.25", drawn, StringComparison.Ordinal);
    }

    [Fact]
    public void ACreditAndACancelledInvoice_AskForNothing()
    {
        var gone = Bill("Leo Okafor", Ravi) with { IsHere = false, WhyNoInvoice = "Not at this centre in January 2027." };
        var credit = Sent(Assert.Single(Make([gone], [Charge(gone, ChargeKind.Credit, new DateOnly(2026, 12, 18), -200, "Deposit")]).Drafts), howToPay: null);

        var text = TextOf(InvoicePdfMaker.Pages([credit]));
        Assert.EndsWith("Credit\n$200.00\nBow Valley Child Care, invoice 12, page 1 of 1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Pay by", text, StringComparison.Ordinal);

        var cancelled = TextOf(InvoicePdfMaker.Pages([MayasInvoice() with { CancelledAtUtc = Recorded, CancelledByName = "Olive Owner", CancelReason = "Wrong fee" }]));
        Assert.Contains("Cancelled. There is nothing to pay on this invoice.", cancelled, StringComparison.Ordinal);
        Assert.DoesNotContain("Pay by", cancelled, StringComparison.Ordinal);
        // The reason is for the centre.
        Assert.DoesNotContain("Wrong fee", cancelled, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongInvoice_GoesOnToAnotherPage_AndTheNextInvoiceStartsItsOwn()
    {
        var family = Enumerable.Range(1, 7).Select(i => Bill($"Child {i} Santos", Ana, [Care(), .. Enumerable.Range(1, 5).Select(_ => Lunch(Guid.NewGuid()))])).ToList();
        var (long1, short2) = (Sent(Assert.Single(Make(family).Drafts)), MayasInvoice() with { Number = 13 });

        var pages = InvoicePdfMaker.Pages([long1, short2]);

        Assert.Equal([(12, 1, 2), (12, 2, 2), (13, 1, 1)], pages.Select(p => (p.InvoiceNumber, p.Number, p.Of)));
        Assert.All(pages, p => Assert.All(p.Pieces, piece => Assert.InRange(piece.Y, 0, InvoicePdfMaker.PageHeight - 30)));
        // A child's name is never the last thing on a page.
        var last = pages[0].Pieces.Where(p => p.Look != InvoicePdfMaker.Look.Small).MaxBy(p => p.Y)!;
        Assert.NotEqual(InvoicePdfMaker.Look.Child, last.Look);
        Assert.Equal(7 * (326.25m + (5 * 45)), long1.Total);
        Assert.Contains($"To pay\n{Money.Format(long1.Total)}", TextOf(pages.Take(2)), StringComparison.Ordinal);

        using var document = PdfDocument.Open(InvoicePdfMaker.Make([long1, short2]));
        Assert.Equal((3, "Invoices for January 2027"), (document.NumberOfPages, document.Information.Title));
    }

    [Fact]
    public void ALongName_StaysClearOfTheAmount()
    {
        var name = string.Join(" ", Enumerable.Repeat("Swimming lessons", 6));
        var maya = Bill("Maya Santos", Ana, new BillLine(BillLineKind.Service, 1234.56m, FeeKind.OtherService, name, Guid.NewGuid()));

        var page = Assert.Single(InvoicePdfMaker.Pages([Sent(Assert.Single(Make([maya]).Drafts))]));

        var amount = page.Pieces.First(p => p is { IsAmount: true, Look: InvoicePdfMaker.Look.Text });
        using var font = InvoicePdfMaker.FontFor(InvoicePdfMaker.Look.Text);
        var lines = page.Pieces.Where(p => p.Text.Contains("Swimming", StringComparison.Ordinal)).ToList();
        Assert.True(lines.Count > 1);
        Assert.Equal(amount.Y, lines[0].Y);
        Assert.All(lines, l => Assert.True(l.X + font.MeasureText(l.Text) < amount.X - font.MeasureText(amount.Text)));
    }

    [Fact]
    public void TheEmail_SaysAllTheInvoiceDoes()
    {
        var email = InvoiceEmails.Sent(MayasInvoice(), "ana@example.test", hasAccount: false, link: null);

        Assert.Equal(("ana@example.test", "Invoice 12 from Bow Valley Child Care: $551.25 by January 1"), (email.To, email.Subject));
        Assert.Equal(
            """
            Here is invoice 12 from Bow Valley Child Care for January 2027.

            Maya Santos
              Full time: 100 hours a month or more: $326.25
              Hot lunch: $45.00
              Credit: Closed on December 23, January 4, 2027: -$50.00

            Leo Santos
              Full time: 100 hours a month or more: $230.00

            To pay: $551.25 by January 1, 2027.

            E-transfer to pay@bowvalley.test
            12 River Road, Calgary
            """.ReplaceLineEndings("\n"), email.Body);

        var nothing = InvoiceEmails.Sent(MayasInvoice() with { Total = 0, HowToPay = null }, "ana@example.test", hasAccount: false, link: null);
        Assert.Equal("Invoice 12 from Bow Valley Child Care: nothing to pay", nothing.Subject);
        Assert.EndsWith("There is nothing to pay.", nothing.Body, StringComparison.Ordinal);
        Assert.EndsWith("This is a credit of $50.00. There is nothing to pay.", InvoiceEmails.Sent(MayasInvoice() with { Total = -50, HowToPay = null }, "ana@example.test", hasAccount: false, link: null).Body, StringComparison.Ordinal);

        var cancelled = InvoiceEmails.Cancelled(MayasInvoice() with { CancelReason = "Wrong fee" }, "ana@example.test");
        Assert.Equal("Invoice 12 from Bow Valley Child Care is cancelled", cancelled.Subject);
        Assert.StartsWith("Bow Valley Child Care cancelled invoice 12 for January 2027, which was $551.25.", cancelled.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("Wrong fee", cancelled.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void AFrenchFamily_GetsItInFrench()
    {
        var invoice = MayasInvoice();

        var (email, text) = Languages.In(Languages.French, () => (InvoiceEmails.Sent(invoice, "ana@example.test", hasAccount: false, link: null), TextOf(InvoicePdfMaker.Pages([invoice]))));

        Assert.Equal("Facture 12 de Bow Valley Child Care : 551,25 $ d'ici le 1er janvier", email.Subject);
        Assert.Contains("Voici la facture 12 de Bow Valley Child Care pour janvier 2027.", email.Body, StringComparison.Ordinal);
        Assert.Contains("À payer : 551,25 $ d'ici le 1er janvier 2027.", email.Body, StringComparison.Ordinal);
        Assert.StartsWith("Facture 12\nBow Valley Child Care\nPour\nAna Santos\nMois\njanvier 2027\nDate\n22 décembre 2026\nPayer d'ici le\n1er janvier 2027\n", text, StringComparison.Ordinal);
        Assert.Contains("À payer\n551,25 $\n", text, StringComparison.Ordinal);
    }

    // The audit log's sentences.

    [Fact]
    public void TheAuditLog_SaysWhatHappened_WithoutTheAmounts()
    {
        void Is(string summary, string[] details, string type, AuditAction action, string changes, string name)
        {
            var said = AuditWords.Describe(type, action, changes, name);
            Assert.Equal(summary, said.Summary);
            Assert.Equal(details, said.Details);
        }

        Is("One-time charge recorded: Maya Santos", ["Zoo trip", "For: January 14, 2027", "Note: Calgary Zoo", "Agreed to by Ana Santos on December 22, 2026"],
            "ChildCharge", AuditAction.Added,
            """{"Kind":{"new":"Service"},"Amount":{"new":25.00},"ChargedOn":{"new":"2027-01-14"},"Note":{"new":"Calgary Zoo"},"AgreedByName":{"new":"Ana Santos"},"AgreedOn":{"new":"2026-12-22"}}""", "Maya Santos|Zoo trip");
        Is("Credit recorded: Maya Santos", ["Credit", "For: January 4, 2027", "Note: Closed on December 23"],
            "ChildCharge", AuditAction.Added, """{"Kind":{"new":"Credit"},"Amount":{"new":-50.00},"ChargedOn":{"new":"2027-01-04"},"Note":{"new":"Closed on December 23"}}""", "Maya Santos|Credit");
        Is("One-time charge taken back: Maya Santos", ["Late pick-up"], "ChildCharge", AuditAction.Modified, """{"TakenBackByName":{"old":null,"new":"Olive"}}""", "Maya Santos|Late pick-up");

        Is("Invoice made: 12, Ana Santos", ["For: January 2027"], "Invoice", AuditAction.Added, """{"Number":{"new":12},"Month":{"new":"2027-01-01"},"Total":{"new":551.25}}""", "12|Ana Santos");
        Is("Invoice emailed: 12, Ana Santos", ["To: ana@example.test"], "Invoice", AuditAction.Modified, """{"EmailedAtUtc":{"old":null,"new":"2026-12-22T17:00:00+00:00"},"EmailedTo":{"old":null,"new":"ana@example.test"}}""", "12|Ana Santos");
        Is("Invoice cancelled: 12, Ana Santos", ["Reason: Wrong fee"],
            "Invoice", AuditAction.Modified, """{"CancelledAtUtc":{"old":null,"new":"2027-01-04T17:00:00+00:00"},"CancelledByName":{"old":null,"new":"Olive"},"CancelReason":{"old":null,"new":"Wrong fee"}}""", "12|Ana Santos");
        Is("Changed centre Bow Valley", ["How families pay: none → E-transfer"], "Centre", AuditAction.Modified, """{"HowToPay":{"old":null,"new":"E-transfer"}}""", "Bow Valley");
    }
}
