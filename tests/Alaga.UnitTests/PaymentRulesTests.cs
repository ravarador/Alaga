using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Billing;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 15: what families paid is set against their invoices, what can be recorded as a
/// payment, and the record of fees charged and collected that the province asks a centre to keep.
/// </summary>
public class PaymentRulesTests
{
    // A Tuesday.
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static readonly DateOnly December = new(2026, 12, 1);

    private static readonly DateOnly January = new(2027, 1, 1);

    private static readonly DateOnly February = new(2027, 2, 1);

    private static readonly DateTimeOffset Recorded = new(2027, 1, 12, 17, 0, 0, TimeSpan.Zero);

    private static BilledAmount Billed(int number, DateOnly dueOn, decimal total) => new(Guid.NewGuid(), number, dueOn, total);

    private static FamilyAccount Account(decimal balance, decimal overdue = 0, DateOnly? since = null, params string[] children) =>
        new(Guid.NewGuid(), "Ana Santos", children, balance, overdue, since);

    // What was paid, against the invoices.

    [Fact]
    public void Money_GoesToTheOldestInvoiceFirst()
    {
        var (december, january, extra) = (Billed(1, December, 326.25m), Billed(2, January, 326.25m), Billed(3, January, 45));
        decimal[] PaidOf(decimal payments)
        {
            var settled = Accounts.Settle([extra, january, december], payments);
            return [settled.Paid[december.InvoiceId], settled.Paid[january.InvoiceId], settled.Paid[extra.InvoiceId], settled.Balance];
        }

        Assert.Equal([0, 0, 0, 697.50m], PaidOf(0));
        Assert.Equal([300, 0, 0, 397.50m], PaidOf(300));
        // Two due on the same day are paid in the order of their numbers.
        Assert.Equal([326.25m, 326.25m, 20, 25], PaidOf(672.50m));
        // What is left over waits for their next invoice.
        Assert.Equal([326.25m, 326.25m, 45, -2.50m], PaidOf(700));
        Assert.Equal(-50, Accounts.Settle([], 50).Balance);
    }

    [Fact]
    public void ACreditInvoice_IsUsedBeforeMoney()
    {
        var (january, february, credit) = (Billed(1, January, 326.25m), Billed(2, February, 326.25m), Billed(3, new DateOnly(2027, 2, 8), -400));

        var settled = Accounts.Settle([january, february, credit], 326.25m);

        Assert.Equal((326.25m, 326.25m, -400m, -73.75m),
            (settled.Paid[january.InvoiceId], settled.Paid[february.InvoiceId], settled.Paid[credit.InvoiceId], settled.Balance));

        // Used in part: the rest of it is still theirs.
        settled = Accounts.Settle([january, credit], 0);
        Assert.Equal((326.25m, -326.25m, -73.75m), (settled.Paid[january.InvoiceId], settled.Paid[credit.InvoiceId], settled.Balance));
        // Two credits, the older one first.
        var older = Billed(4, January, -100);
        settled = Accounts.Settle([january, credit, older], 0);
        Assert.Equal((-100m, -226.25m), (settled.Paid[older.InvoiceId], settled.Paid[credit.InvoiceId]));
    }

    [Fact]
    public void MoneyGivenBack_IsNoLongerTheirs()
    {
        // They paid an invoice that was cancelled, got part of it back, and the rest goes to the new one.
        var again = Billed(2, January, 200);
        Assert.Equal((200m, 0m), (Accounts.Settle([again], 326.25m - 126.25m).Paid[again.InvoiceId], Accounts.Settle([again], 326.25m - 126.25m).Balance));

        // The payment turned out to be a mistake after money was given back for it: they owe that too.
        var settled = Accounts.Settle([again], -126.25m);
        Assert.Equal((0m, 326.25m), (settled.Paid[again.InvoiceId], settled.Balance));
    }

    [Fact]
    public void WhatWasCollected_IsSharedOutByChild()
    {
        var (leo, maya, zoe) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        InvoiceLineRow Line(Guid child, decimal amount) => new(child, "", new BillLine(BillLineKind.Care, amount), null);
        decimal[] ByChild(InvoiceLineRow[] lines, decimal paid) => [.. Accounts.PaidByChild(lines, paid).OrderBy(c => c.Key == leo ? 0 : c.Key == maya ? 1 : 2).Select(c => c.Value)];

        InvoiceLineRow[] family = [Line(leo, 410), Line(leo, 45), Line(maya, 326.25m)];
        Assert.Equal([455, 326.25m], ByChild(family, 781.25m));
        Assert.Equal([0, 0], ByChild(family, 0));
        Assert.Equal([455, 145], ByChild(family, 600));

        // What comes off for one child pays part of the others'.
        InvoiceLineRow[] withCredit = [Line(leo, -50), Line(maya, 326.25m), Line(zoe, 230)];
        Assert.Equal([-50, 326.25m, 230], ByChild(withCredit, 506.25m));
        Assert.Equal([-50, 326.25m, 23.75m], ByChild(withCredit, 300));

        // A credit invoice of which some was used for another month.
        InvoiceLineRow[] credit = [Line(leo, -200), Line(maya, -100), Line(zoe, 20)];
        Assert.Equal([-200, -100, 20], ByChild(credit, -280));
        Assert.Equal([-120, 0, 20], ByChild(credit, -100));
    }

    [Theory]
    [InlineData("326.25", "0", "2027-01-12", "Pay by January 12, 2027", "Payer d'ici le 12 janvier 2027", false)]
    [InlineData("326.25", "0", "2027-01-11", "$326.25 overdue since January 11, 2027", "326,25 $ en retard depuis le 11 janvier 2027", true)]
    [InlineData("326.25", "200", "2027-01-01", "$126.25 overdue since January 1, 2027", "126,25 $ en retard depuis le 1er janvier 2027", true)]
    [InlineData("326.25", "200", "2027-02-01", "$126.25 left, by February 1, 2027", "Reste 126,25 $, d'ici le 1er février 2027", false)]
    [InlineData("326.25", "326.25", "2027-01-01", "Paid", "Payée", false)]
    [InlineData("0", "0", "2027-01-01", "Nothing to pay", "Rien à payer", false)]
    [InlineData("-50", "0", "2027-01-01", "Credit, $50.00 left", "Crédit, reste 50,00 $", false)]
    [InlineData("-50", "-20", "2027-01-01", "Credit, $30.00 left", "Crédit, reste 30,00 $", false)]
    [InlineData("-50", "-50", "2027-01-01", "Credit, all used", "Crédit, entièrement utilisé", false)]
    public void AnInvoice_SaysHowItStands(string total, string paid, string dueOn, string english, string french, bool isOverdue)
    {
        var standing = new InvoiceStanding(Dollars(total), Dollars(paid), Day(dueOn), Today);

        Assert.Equal((english, isOverdue), (standing.Text, standing.IsOverdue));
        Assert.Equal(french, Languages.In(Languages.French, () => standing.Text));
    }

    [Fact]
    public void AnAccount_SaysWhatIsOwed_AndSinceWhen()
    {
        var (december, january, february) = (Billed(1, December, 326.25m), Billed(2, January, 326.25m), Billed(3, February, 326.25m));
        FamilyAccount Of(decimal paid, params BilledAmount[] invoices) =>
            FamilyAccount.Make(Guid.NewGuid(), "Ana Santos", ["Leo Santos", "Maya Santos"], invoices, Accounts.Settle(invoices, paid), Today);

        var late = Of(100, december, january, february);
        Assert.Equal((878.75m, 552.50m, December, 0m), (late.Balance, late.Overdue, late.OverdueSince!.Value, late.Credit));
        Assert.Equal("Ana Santos owes $878.75, $552.50 of it overdue since December 1, 2026.", late.Text);
        Assert.Equal("Ana Santos owes $326.25, overdue since January 1, 2027.", Of(326.25m, december, january).Text);
        Assert.Equal("Ana Santos owes $326.25.", Of(652.50m, december, january, february).Text);
        Assert.Equal("Ana Santos owes nothing.", Of(326.25m, december).Text);
        var ahead = Of(400, december);
        Assert.Equal((73.75m, "Ana Santos has a credit of $73.75."), (ahead.Credit, ahead.Text));

        // An invoice due today isn't late.
        Assert.Null(Of(0, Billed(4, Today, 20)).OverdueSince);

        Assert.Equal("Ana Santos (Leo Santos, Maya Santos)", late.Label);
        Assert.Equal("Ana Santos", Account(0).Label);
        Assert.Equal("Ana Santos doit 878,75 $, dont 552,50 $ en retard depuis le 1er décembre 2026.", Languages.In(Languages.French, () => late.Text));
    }

    [Fact]
    public void ACentre_SaysWhatItsFamiliesOweInAll()
    {
        var (owes, late, ahead) = (Account(326.25m), Account(500, 171.25m, January), Account(-50));
        // One family's credit doesn't pay for another.
        Assert.Equal(new CentreBalance(826.25m, 171.25m), CentreBalance.Of([owes, late, ahead]));

        void Says(string english, string french, params FamilyAccount[] accounts)
        {
            Assert.Equal(english, CentreBalance.Of(accounts).Text);
            Assert.Equal(french, Languages.In(Languages.French, () => CentreBalance.Of(accounts).Text));
        }
        Says("$826.25 owed, $171.25 of it overdue", "826,25 $ à recevoir, dont 171,25 $ en retard", owes, late, ahead);
        Says("$326.25 owed", "326,25 $ à recevoir", owes, ahead);
        Says("$171.25 overdue", "171,25 $ en retard", Account(171.25m, 171.25m, January));
        Says("Nothing owed", "Rien à recevoir", ahead);
    }

    // What can be recorded.

    [Fact]
    public void APayment_NeedsWhoPaid_AnAmount_ADay_AndHow()
    {
        var ana = Account(326.25m, 326.25m, January);
        var good = new PaymentInput(ana.ContactId, false, 326.25m, Today, PaymentMethod.ETransfer, "CA3x7");
        IReadOnlyList<string> Check(PaymentInput input, FamilyAccount? account) => PaymentRules.Check(input, account, Today);

        Assert.Empty(Check(good, ana));
        Assert.Equal(
            ["Choose who paid.", "Enter the amount.", "Choose the day, from January 12, 2026 to today.", "Choose how it was paid."],
            Check(new(null, false, null, null, null, null), null));
        // More than they owe is a credit for later, and a year back is as far as it goes.
        Assert.Empty(Check(good with { Amount = 1000, PaidOn = new DateOnly(2026, 1, 12), Reference = null }, ana));
        Assert.Equal(["Choose the day, from January 12, 2026 to today."], Check(good with { PaidOn = new DateOnly(2026, 1, 11) }, ana));
        Assert.Equal(["Choose the day, from January 12, 2026 to today."], Check(good with { PaidOn = Today.AddDays(1) }, ana));
        Assert.Equal(["Enter the amount."], Check(good with { Amount = 0 }, ana));
        Assert.Equal(["Enter the amount."], Check(good with { Amount = -20 }, ana));
        Assert.Equal(["Enter the amount in dollars and cents."], Check(good with { Amount = 20.005m }, ana));
        Assert.Equal(["Check the amount: it is over $50,000.00."], Check(good with { Amount = 50_000.01m }, ana));
        Assert.Equal(["Keep the reference to 100 characters."], Check(good with { Reference = new string('7', 101) }, ana));
    }

    [Fact]
    public void MoneyGivenBack_IsAtMostTheirCredit()
    {
        IReadOnlyList<string> Check(decimal amount, decimal balance) =>
            PaymentRules.Check(new(Guid.NewGuid(), true, amount, Today, PaymentMethod.Cheque, "Cheque 118"), Account(balance), Today);

        Assert.Empty(Check(73.75m, -73.75m));
        Assert.Equal(["They have a credit of $73.75, so no more than that can be given back."], Check(73.76m, -73.75m));
        string[] none = ["They have no credit to give back. Cancel an invoice, or add a credit under One-time charges, first."];
        Assert.Equal(none, Check(20, 0));
        Assert.Equal(none, Check(20, 326.25m));
    }

    [Fact]
    public void EveryWayToPay_HasItsWords_InBothLanguages()
    {
        Assert.Equal(["E-transfer", "Cheque", "Cash", "Direct deposit", "Debit or credit card", "Another way"], PaymentMethods.All.Select(PaymentMethods.Describe));
        Assert.Equal(
            ["Virement Interac", "Chèque", "Argent comptant", "Dépôt direct", "Carte de débit ou de crédit", "Autre moyen"],
            Languages.In(Languages.French, () => PaymentMethods.All.Select(PaymentMethods.Describe).ToList()));

        PaymentRow Row(decimal amount, string? reference) => new(Guid.NewGuid(), Guid.NewGuid(), Today, PaymentMethod.Cheque, amount, reference, Recorded, "Olive Owner");
        var (paid, back) = (Row(326.25m, "118"), Row(-50, null));
        Assert.Equal(("$326.25 from Ana Santos, January 12, 2027", "Cheque, 118"), (paid.Text("Ana Santos"), paid.How));
        Assert.Equal(("$50.00 given back to Ana Santos, January 12, 2027", "Cheque"), (back.Text("Ana Santos"), back.How));
        Assert.Equal("Remboursement de 50,00 $ à Ana Santos, le 12 janvier 2027", Languages.In(Languages.French, () => back.Text("Ana Santos")));
    }

    // The record of fees charged and collected.

    private static readonly FeeRow FullTime = new(Guid.NewGuid(), FeeKind.FullTime, null, false, null, [new PriceRow(new DateOnly(2026, 4, 1), 326.25m, Recorded, "Olive Owner")]);

    private static ChildBill Bill(string name, string? whyNoInvoice = null) => new(Guid.NewGuid(), name, CareProgram.DayCare, 10_260, FullTime, [], null, whyNoInvoice, [], []);

    private static InvoiceRow Invoice(int number, string payer, params (ChildBill Child, BillLine Line)[] lines) => new(
        Guid.NewGuid(), Guid.NewGuid(), "Bow Valley Child Care", number, January, Guid.NewGuid(), payer, null, new DateOnly(2026, 12, 22), January, lines.Sum(l => l.Line.Amount),
        Recorded, "Olive Owner", null, null, null, null, null, [.. lines.Select(l => new InvoiceLineRow(l.Child.ChildId, l.Child.Name, l.Line, null))]);

    private static BillLine OneTime(ChargeKind kind, decimal amount, string? name = null) =>
        new(BillLineKind.Charge, amount, Name: name, Charge: new OneTimeCharge(Guid.NewGuid(), kind, null, Today));

    private static readonly FeeRecordChild Known = new(new DateOnly(2024, 5, 1), ["Ana Santos, 403-555-0101, ana@example.test", "Rui Santos, 403-555-0102"]);

    [Fact]
    public void TheRecord_HasWhatWasChargedForAChild_AndHowMuchOfItWasCollected()
    {
        var (maya, leo) = (Bill("Maya Santos"), Bill("Leo Santos"));
        var family = Invoice(1, "Ana Santos",
            (leo, new(BillLineKind.Care, 700)), (leo, new(BillLineKind.Subsidy, -266)),
            (maya, new(BillLineKind.Care, 326.25m, FeeKind.FullTime)), (maya, new(BillLineKind.Service, 45, FeeKind.Meals, "Hot lunch", Guid.NewGuid())),
            (maya, OneTime(ChargeKind.Service, 25, "Zoo trip")), (maya, OneTime(ChargeKind.LatePickUp, 20)), (maya, OneTime(ChargeKind.Credit, -50)));
        var later = Invoice(2, "Rui Santos", (maya, new(BillLineKind.Service, 30, FeeKind.OtherService, "Skating", Guid.NewGuid())));
        Assert.Equal((800.25m, 30m), (family.Total, later.Total));

        // Of the first, $600 came in: Leo's $434 comes first, then $166 of Maya's.
        var row = FeeRecords.Row(January, maya, reason: null, Known, [later, family], new Dictionary<Guid, decimal> { [family.Id] = 600, [later.Id] = 30 });

        Assert.Equal((326.25m, 100m, -30m, 0m, 396.25m), (row.Care, row.Services, row.Other, row.Province, row.Charged));
        Assert.Equal((196m, 10_260, "Full time: 100 hours a month or more", null), (row.Collected, row.ExpectedMinutes!.Value, row.Fee, row.Note));
        Assert.Equal(["Ana Santos", "Rui Santos"], row.Payers);
        Assert.Equal([1, 2], row.Invoices);
        var leos = FeeRecords.Row(January, leo, "Lower fee agreed", Known, [family], new Dictionary<Guid, decimal> { [family.Id] = 600 });
        Assert.Equal((700m, -266m, 434m, 434m, "Lower fee agreed"), (leos.Care, leos.Province, leos.Charged, leos.Collected, leos.Note));

        // A child nobody was billed for says why.
        Assert.Equal((0m, 0m, "Not billed yet"), (FeeRecords.Row(January, Bill("Noah Lee"), null, Known, [family], new Dictionary<Guid, decimal>()) is var none ? (none.Charged, none.Collected, none.Note) : default));
        Assert.Equal("Another ministry pays", FeeRecords.Row(January, Bill("Kai Fox", "Another ministry pays"), "Another ministry pays", Known, [], new Dictionary<Guid, decimal>()).Note);
    }

    [Fact]
    public void TheRecord_IsAFileASpreadsheetReads()
    {
        var maya = Bill("Maya \"May\" Santos");
        var invoice = Invoice(1, "=Ana Santos", (maya, new(BillLineKind.Care, 326.25m, FeeKind.FullTime)), (maya, OneTime(ChargeKind.Credit, -50)));
        List<FeeRecordRow> rows =
        [
            FeeRecords.Row(January, maya, null, Known, [invoice], new Dictionary<Guid, decimal> { [invoice.Id] = 276.25m }),
            FeeRecords.Row(February, maya with { UsualMinutes = null }, null, Known with { Guardians = [] }, [], new Dictionary<Guid, decimal>()),
        ];

        Assert.Equal(
            "Month,Child,Date of birth,Parents and guardians,Hours expected,Fee,Care fee,Optional services,Other charges and credits,Paid by the province,"
            + "Charged to the family,Collected from the family,Who pays,Invoices,Note\r\n"
            + "2027-01,\"Maya \"\"May\"\" Santos\",2024-05-01,\"Ana Santos, 403-555-0101, ana@example.test; Rui Santos, 403-555-0102\",171.00,Full time: 100 hours a month or more,"
            + "326.25,0.00,-50.00,0.00,276.25,276.25,'=Ana Santos,1,\r\n"
            + "2027-02,\"Maya \"\"May\"\" Santos\",2024-05-01,,,,0.00,0.00,0.00,0.00,0.00,0.00,,,Not billed yet\r\n",
            FeeRecords.Csv(rows));
        Assert.StartsWith("Mois,Enfant,Date de naissance,Parents et tuteurs,Heures prévues,Tarif,Frais de garde,", Languages.In(Languages.French, () => FeeRecords.Csv(rows)), StringComparison.Ordinal);

        Assert.Equal("fees-bow-valley-child-care-2026-04-to-2027-03.csv", FeeRecords.FileName("Bow Valley Child Care", new(2026, 4, 1), new(2027, 3, 1)));
        // A year at most, and not backwards.
        Assert.True(FeeRecords.CanDownload(new(2026, 4, 1), new(2027, 3, 1)));
        Assert.True(FeeRecords.CanDownload(January, January));
        Assert.False(FeeRecords.CanDownload(new(2026, 4, 1), new(2027, 4, 1)));
        Assert.False(FeeRecords.CanDownload(February, January));
    }

    // The audit log's sentences.

    [Fact]
    public void TheAuditLog_SaysWhoPaid_WithoutTheAmount()
    {
        static (string, string) Said(AuditAction action, string changes)
        {
            var (summary, details) = AuditWords.Describe("FamilyPayment", action, changes, "Ana Santos");
            return (summary, string.Join(" | ", details));
        }

        Assert.Equal(("Payment recorded: Ana Santos", "Day: January 2, 2027 | How: E-transfer | Reference: CA3x7"),
            Said(AuditAction.Added, """{"PaidOn":{"new":"2027-01-02"},"Method":{"new":"ETransfer"},"Amount":{"new":326.25},"Reference":{"new":"CA3x7"}}"""));
        Assert.Equal(("Money given back: Ana Santos", "Day: January 9, 2027 | How: Cheque"),
            Said(AuditAction.Added, """{"PaidOn":{"new":"2027-01-09"},"Method":{"new":"Cheque"},"Amount":{"new":-50.00}}"""));
        Assert.Equal(("Payment removed: Ana Santos", ""), Said(AuditAction.Modified, """{"TakenBackByName":{"old":null,"new":"Olive"}}"""));
    }

    private static decimal Dollars(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
