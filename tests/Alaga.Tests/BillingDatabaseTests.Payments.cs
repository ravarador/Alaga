using System.Security.Claims;
using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Billing;
using Alaga.Web.Children;
using Alaga.Web.Dashboard;
using Alaga.Web.Identity;
using Alaga.Web.Inspection;
using Alaga.Web.Photos;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 15, against SQL Server: payments recorded by hand, what each family still owes, and
/// the record of fees charged and collected. The same payment is recorded once, also by two people at the
/// same moment, and stays as it was recorded until somebody takes it back.
/// </summary>
public partial class BillingDatabaseTests
{
    // A Monday, after January's invoices were due.
    private static readonly DateOnly Jan4 = new(2027, 1, 4);

    private PaymentService Payments(ClaimsPrincipal user, DateOnly? today = null) =>
        new(new SignedInDatabase(fixture, user), new CurrentUser { User = user }, new SteppingTime(today ?? Jan4));

    private static PaymentInput Paid(Guid payerId, decimal amount, DateOnly? on = null, PaymentMethod method = PaymentMethod.ETransfer, string? reference = null) =>
        new(payerId, false, amount, on ?? Jan4, method, reference);

    /// <summary>Maya's and Zara's families, each with an invoice of $326.25 for January, due on the 1st.</summary>
    private async Task<(Place Place, Child Maya, Child Zara, Guid Ana, Guid Ravi)> SavedFamiliesAsync(string name)
    {
        var place = await SavedPlaceAsync(name);
        await SetPricesAsync(place);
        var (maya, zara) = (place.Child("Maya", "Santos", place.Foxes), place.Child("Zara", "Patel", place.Foxes));
        var (ana, ravi) = (place.Contact(maya, "Ana Santos", "ana@example.test"), place.Contact(zara, "Ravi Patel", null));
        ((Contact)ana[0]).Phone = "403-555-0101";
        await SaveAsync([maya, zara, place.Week(maya, 8, 17), place.Week(zara, 8, 17), .. ana, .. ravi]);
        var invoices = Invoices(Director(place));
        Assert.Equal(2, (await invoices.SendAsync(place.Main.Id, January, January, All((await invoices.MonthAsync(place.Main.Id, January))!))).Sent);
        return (place, maya, zara, ((Contact)ana[0]).Id, ((Contact)ravi[0]).Id);
    }

    private static async Task<List<string>> AccountsAsync(PaymentService payments, Guid centreId) =>
        [.. (await payments.SheetAsync(centreId))!.Accounts.Select(a => a.Text)];

    [Fact]
    public async Task WhatAFamilyPays_GoesToItsOldestInvoice_AndWhatIsLeftIsACredit()
    {
        var (place, maya, _, ana, ravi) = await SavedFamiliesAsync("Payments recorded");
        // A child who starts in March: a deposit can come before the first invoice.
        var soon = place.Child("Noah", "Lee", null, starts: new(2027, 3, 1));
        var mia = place.Contact(soon, "Mia Lee", null);
        await SaveAsync([soon, .. mia]);
        var payments = Payments(Bookkeeper(place));
        Assert.Equal(
            ["Ana Santos owes $326.25, overdue since January 1, 2027.", "Ravi Patel owes $326.25, overdue since January 1, 2027.", "Mia Lee owes nothing."],
            await AccountsAsync(payments, place.Main.Id));
        // On the day to pay by they aren't late.
        Assert.Equal("Ana Santos owes $326.25.", (await AccountsAsync(Payments(Bookkeeper(place), January), place.Main.Id))[0]);

        Assert.Empty(await payments.AddAsync(place.Main.Id, Paid(ana, 300, new(2027, 1, 2), reference: " CA3x7 ")));
        Assert.Empty(await payments.AddAsync(place.Main.Id, Paid(((Contact)mia[0]).Id, 200, method: PaymentMethod.Cash)));

        var sheet = (await payments.SheetAsync(place.Main.Id))!;
        Assert.Equal(
            ["Ravi Patel owes $326.25, overdue since January 1, 2027.", "Ana Santos owes $26.25, overdue since January 1, 2027.", "Mia Lee has a credit of $200.00."],
            sheet.Accounts.Select(a => a.Text).OrderByDescending(t => t.Contains("326", StringComparison.Ordinal)));
        Assert.Equal(["$200.00 from Mia Lee, January 4, 2027", "$300.00 from Ana Santos, January 2, 2027"], sheet.Lately.Select(p => p.Text(sheet.NameOf(p))));
        Assert.Equal((January, January, "E-transfer, CA3x7", "Bill Books"), (sheet.FirstMonth!.Value, sheet.LastMonth!.Value, sheet.Lately[1].How, sheet.Lately[1].RecordedByName));

        // The invoices say so too, on the month's page and on their own.
        var invoices = Invoices(Director(place), today: Jan4);
        var sent = (await invoices.MonthAsync(place.Main.Id, January))!.Sent;
        Assert.Equal(["$26.25 overdue since January 1, 2027", "$326.25 overdue since January 1, 2027"], sent.Select(s => s.Standing!.Text));
        Assert.Equal((300m, 26.25m), ((await invoices.InvoiceAsync(sent[0].Invoice.Id))!.Standing!.Paid, sent[0].Standing!.Owed));

        // She pays too much, and some of it is given back: no more than her credit.
        Assert.Empty(await payments.AddAsync(place.Main.Id, Paid(ana, 100, method: PaymentMethod.Cheque, reference: "118")));
        var back = new PaymentInput(ana, true, 73.76m, Jan4, PaymentMethod.Cheque, null);
        Assert.Equal(["They have a credit of $73.75, so no more than that can be given back."], await payments.AddAsync(place.Main.Id, back));
        Assert.Empty(await payments.AddAsync(place.Main.Id, back with { Amount = 23.75m }));
        var account = (await payments.AccountAsync(place.Main.Id, ana))!;
        Assert.Equal(("Ana Santos has a credit of $50.00.", "ana@example.test", "Maya Santos"), (account.Account.Text, account.Email, Assert.Single(account.Account.Children)));
        Assert.Equal([(1, January, "Paid")], account.Invoices.Select(i => (i.Number, i.Month, i.Standing.Text)));
        Assert.Equal([-23.75m, 100, 300], account.Payments.Select(p => p.Amount));

        // February's invoice is paid from it; cancelling January's leaves her more.
        var february = Invoices(Director(place), today: Jan4);
        Assert.Equal(2, (await february.SendAsync(place.Main.Id, February, February, All((await february.MonthAsync(place.Main.Id, February))!))).Sent);
        account = (await payments.AccountAsync(place.Main.Id, ana))!;
        Assert.Equal(("Ana Santos owes $276.25.", new DateOnly?()), (account.Account.Text, account.Account.OverdueSince));
        Assert.Equal(["$276.25 left, by February 1, 2027", "Paid"], account.Invoices.Select(i => i.Standing.Text));
        Assert.Null(await february.CancelAsync(sent[0].Invoice.Id, "Closed in January"));
        Assert.Equal("Ana Santos has a credit of $50.00.", (await payments.AccountAsync(place.Main.Id, ana))!.Account.Text);
        Assert.Null((await february.InvoiceAsync(sent[0].Invoice.Id))!.Standing);

        // A payment recorded by mistake is taken back, once.
        var cheque = account.Payments.Single(p => p.Reference == "118");
        Assert.Null(await payments.TakeBackAsync(place.Main.Id, cheque.Id));
        Assert.Equal(PaymentService.PaymentNotFound, await payments.TakeBackAsync(place.Main.Id, cheque.Id));
        Assert.Equal("Ana Santos owes $50.00.", (await payments.AccountAsync(place.Main.Id, ana))!.Account.Text);

        // Nobody the centre bills, and somebody it does without an invoice.
        Assert.Null(await payments.AccountAsync(place.Main.Id, Guid.NewGuid()));
        Assert.Null(await payments.AccountAsync(place.West.Id, ana));
        Assert.Equal(["Choose who paid."], await payments.AddAsync(place.West.Id, Paid(ana, 20)));
        Assert.Empty((await payments.AccountAsync(place.Main.Id, ((Contact)mia[0]).Id))!.Invoices);

        // Whoever paid is kept on file, with no child and no invoice of theirs.
        var children = new ChildrenService(
            new SignedInDatabase(fixture, Owner(place)), new CurrentUser { User = Owner(place) }, TimeProvider.System, Links, new FileSystemPhotoStore(Path.GetTempPath()));
        await children.RemoveContactAsync(((ChildContact)mia[1]).Id);
        Assert.Equal(("Mia Lee has a credit of $200.00.", 0), (await payments.AccountAsync(place.Main.Id, ((Contact)mia[0]).Id))!.Account is var kept ? (kept.Text, kept.Children.Count) : default);

        var lines = await LogAsync(place);
        Assert.Contains("Payment recorded: Ana Santos | Day: January 2, 2027 | How: E-transfer | Reference: CA3x7", lines);
        Assert.Contains("Money given back: Ana Santos | Day: January 4, 2027 | How: Cheque", lines);
        Assert.Contains("Payment removed: Ana Santos", lines);
        Assert.DoesNotContain(lines, l => l.Contains("300", StringComparison.Ordinal) || l.Contains("23.75", StringComparison.Ordinal) || l.Contains("FamilyPayment", StringComparison.Ordinal));
        Assert.Contains($"{maya.FirstName} {maya.LastName}", (await payments.SheetAsync(place.Main.Id))!.Accounts.Single(a => a.ContactId == ana).Label, StringComparison.Ordinal);
        Assert.Equal("Ravi Patel owes $652.50, $326.25 of it overdue since January 1, 2027.", (await payments.AccountAsync(place.Main.Id, ravi))!.Account.Text);
    }

    /// <summary>The page that compares the centres of an organisation (Milestone 4.3, task 2) has what each one's families owe.</summary>
    [Fact]
    public async Task TheCentresSideBySide_SayWhatTheirFamiliesOwe()
    {
        var (place, _, _, ana, ravi) = await SavedFamiliesAsync("Payments compared");
        async Task<List<(string Name, string? Balance, bool CanOpenPayments)>> SeenByAsync(ClaimsPrincipal user)
        {
            var (database, person) = (new SignedInDatabase(fixture, user), new CurrentUser { User = user });
            var clock = new SteppingTime(Jan4);
            return [.. (await new OrganisationDashboardService(database, person, clock, new InspectionService(database, person, clock)).CentresAsync())
                .Select(c => (c.Name, c.Balance?.Text, c.CanOpenPayments))];
        }
        var (main, toronto, west) = (place.Main.Name, place.Toronto.Name, place.West.Name);
        Assert.Equal([(main, "$652.50 overdue", true), (toronto, null, true), (west, "Nothing owed", true)], await SeenByAsync(Owner(place)));

        // Ana pays too much, which isn't set against what Ravi owes. Then February's invoices are sent.
        Assert.Empty(await Payments(Director(place)).AddAsync(place.Main.Id, Paid(ana, 400)));
        Assert.Empty(await Payments(Director(place)).AddAsync(place.Main.Id, Paid(ravi, 100)));
        Assert.Equal("$226.25 overdue", (await SeenByAsync(Owner(place)))[0].Balance);
        var invoices = Invoices(Director(place), today: Jan4);
        Assert.Equal(2, (await invoices.SendAsync(place.Main.Id, February, February, All((await invoices.MonthAsync(place.Main.Id, February))!))).Sent);

        // A regional manager compares the centres they look after, but has no billing.
        var regional = SignedInDatabase.Person(place.Organisation.Id, Role.RegionalManager, place.Main.Id);
        Assert.Equal([(main, "$805.00 owed, $226.25 of it overdue", false)], await SeenByAsync(regional));
    }

    [Fact]
    public async Task TheSamePayment_IsRecordedOnce_AlsoByTwoPeopleAtOnce()
    {
        var (place, _, _, ana, ravi) = await SavedFamiliesAsync("Payments raced");
        var (olive, bill) = (Payments(Owner(place)), Payments(Bookkeeper(place)));
        const string again = "The same payment is on file already. If this is another one, give it a reference of its own.";

        // Both have the bank's list open.
        var results = await Task.WhenAll(olive.AddAsync(place.Main.Id, Paid(ana, 326.25m)), bill.AddAsync(place.Main.Id, Paid(ana, 326.25m)));

        Assert.Equal([0, 1], results.Select(r => r.Count).Order());
        Assert.Equal(again, results.SelectMany(r => r).Single());
        Assert.Equal([again], await olive.AddAsync(place.Main.Id, Paid(ana, 326.25m, reference: " ")));
        // Two notes of $20 on one day, told apart by a reference; the same from another family is another payment.
        Assert.Empty(await olive.AddAsync(place.Main.Id, Paid(ana, 20, method: PaymentMethod.Cash)));
        Assert.Empty(await olive.AddAsync(place.Main.Id, Paid(ana, 20, method: PaymentMethod.Cash, reference: "Second envelope")));
        Assert.Empty(await olive.AddAsync(place.Main.Id, Paid(ravi, 20, method: PaymentMethod.Cash)));

        // Taken back by both at once: one of them did.
        var payment = (await olive.AccountAsync(place.Main.Id, ana))!.Payments.Single(p => p.Amount == 326.25m);
        var problems = await Task.WhenAll(olive.TakeBackAsync(place.Main.Id, payment.Id), bill.TakeBackAsync(place.Main.Id, payment.Id));
        Assert.Single(problems, p => p is null);
        Assert.Single(problems, p => p == PaymentService.PaymentNotFound);
        // Then it can be recorded again.
        Assert.Empty(await bill.AddAsync(place.Main.Id, Paid(ana, 326.25m)));
        Assert.Equal(366.25m, (await olive.AccountAsync(place.Main.Id, ana))!.Payments.Sum(p => p.Amount));
    }

    [Fact]
    public async Task TheRecordOfFees_HasWhatWasChargedAndCollected_ForEachChildAndMonth()
    {
        var (place, _, zara, ana, _) = await SavedFamiliesAsync("Payments listed");
        // Leo comes in February, and nobody is billed for Kai.
        var (leo, kai) = (place.Child("Leo", "Tran", place.Foxes, starts: February), place.Child("Kai", "Fox", place.Foxes));
        await SaveAsync([leo, kai, place.Week(leo, 8, 17), place.Week(kai, 8, 17), .. place.Contact(leo, "Bo Tran", null)]);
        Assert.Empty(await Billing(Director(place)).RecordAsync(place.Main.Id, kai.Id, new(December, null, null, null, true, "Foster care: the province pays", null)));
        Assert.Empty(await Payments(Director(place)).AddAsync(place.Main.Id, Paid(ana, 300)));

        // On February 2 nobody was billed for February yet.
        var file = (await Payments(Director(place), new(2027, 2, 2)).FeeRecordAsync(place.Main.Id, January, new(2027, 3, 1)))!;

        Assert.Equal("fees-payments-listed-main-2027-01-to-2027-03.csv", file.FileName);
        const string full = "Full time: 100 hours a month or more";
        Assert.Equal(
        [
            "2027-01,Kai Fox,2024-05-01,,180.00,,0.00,0.00,0.00,0.00,0.00,0.00,,,Foster care: the province pays",
            $"2027-01,Maya Santos,2024-05-01,\"Ana Santos, 403-555-0101, ana@example.test\",180.00,{full},326.25,0.00,0.00,0.00,326.25,300.00,Ana Santos,1,",
            $"2027-01,Zara Patel,2024-05-01,Ravi Patel,180.00,{full},326.25,0.00,0.00,0.00,326.25,0.00,Ravi Patel,2,",
            "2027-02,Kai Fox,2024-05-01,,171.00,,0.00,0.00,0.00,0.00,0.00,0.00,,,Foster care: the province pays",
            "2027-02,Leo Tran,2024-05-01,Bo Tran,171.00,,0.00,0.00,0.00,0.00,0.00,0.00,,,Not billed yet",
            "2027-02,Maya Santos,2024-05-01,\"Ana Santos, 403-555-0101, ana@example.test\",171.00,,0.00,0.00,0.00,0.00,0.00,0.00,,,Not billed yet",
            "2027-02,Zara Patel,2024-05-01,Ravi Patel,171.00,,0.00,0.00,0.00,0.00,0.00,0.00,,,Not billed yet",
        ], file.Csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1));

        // A child whose record ended since is still on it for the month they were billed.
        Assert.Empty(await Billing(Director(place)).RecordAsync(place.Main.Id, zara.Id, new(December, null, null, null, false, null, new(2026, 12, 31))));
        file = (await Payments(Director(place), new(2027, 2, 2)).FeeRecordAsync(place.Main.Id, January, February))!;
        Assert.Contains("\r\n2027-01,Zara Patel,", file.Csv, StringComparison.Ordinal);
        Assert.DoesNotContain("\r\n2027-02,Zara Patel,", file.Csv, StringComparison.Ordinal);

        // At most a year, and not from a month after the last.
        Assert.Null(await Payments(Director(place)).FeeRecordAsync(place.Main.Id, January, new(2028, 1, 1)));
        Assert.Null(await Payments(Director(place)).FeeRecordAsync(place.Main.Id, February, January));
    }

    [Fact]
    public async Task OnlyTheCentresOwnerDirectorAndBillingAdmins_RecordPayments()
    {
        var (place, _, _, ana, _) = await SavedFamiliesAsync("Payments guarded");
        var other = await SavedPlaceAsync("Payments elsewhere");
        Assert.Empty(await Payments(Director(place)).AddAsync(place.Main.Id, Paid(ana, 300)));
        var payment = (await Payments(Director(place)).AccountAsync(place.Main.Id, ana))!.Payments.Single();

        foreach (var user in new[]
        {
            SignedInDatabase.Person(place.Organisation.Id, Role.Educator, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.RegionalManager, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Parent, place.Main.Id),
            SignedInDatabase.Person(place.Organisation.Id, Role.Director, place.West.Id),
            SignedInDatabase.Person(other.Organisation.Id, Role.Owner, null),
        })
        {
            var payments = Payments(user);
            Assert.DoesNotContain(place.Main.Id, (await payments.CentresAsync()).Select(c => c.Id));
            Assert.Null(await payments.SheetAsync(place.Main.Id));
            Assert.Null(await payments.AccountAsync(place.Main.Id, ana));
            Assert.Equal([BillingAccess.CentreNotFound], await payments.AddAsync(place.Main.Id, Paid(ana, 26.25m)));
            Assert.Equal(PaymentService.PaymentNotFound, await payments.TakeBackAsync(place.Main.Id, payment.Id));
            Assert.Null(await payments.FeeRecordAsync(place.Main.Id, January, January));
        }

        // The owner has both Alberta centres and never Ontario's, and reaches a centre's payment only through it.
        var owner = Payments(Owner(place));
        Assert.Equal([place.Main.Id, place.West.Id], (await owner.CentresAsync()).Select(c => c.Id));
        Assert.Null(await owner.SheetAsync(place.Toronto.Id));
        Assert.Null(await owner.FeeRecordAsync(place.Toronto.Id, January, January));
        Assert.Equal(PaymentService.PaymentNotFound, await owner.TakeBackAsync(place.West.Id, payment.Id));
        Assert.Empty((await owner.SheetAsync(place.West.Id))!.Accounts);
        Assert.True((await owner.SheetAsync(place.Main.Id))!.CanOpenRecord);
        // The record has birth dates and phone numbers, which a billing admin doesn't see.
        var books = Payments(Bookkeeper(place));
        Assert.False((await books.SheetAsync(place.Main.Id))!.CanOpenRecord);
        Assert.Null(await books.FeeRecordAsync(place.Main.Id, January, January));
        Assert.Null(await books.TakeBackAsync(place.Main.Id, payment.Id));
    }

    [Fact]
    public async Task TheDatabase_KeepsPaymentsInTheirOrganisation_AndAsTheyWereRecorded()
    {
        var place = await SavedPlaceAsync("Payments kept");
        var other = await SavedPlaceAsync("Payments outsider");
        var maya = place.Child("Maya", "Santos", place.Foxes);
        var ana = place.Contact(maya, "Ana Santos", null);
        await SaveAsync([maya, .. ana]);
        FamilyPayment Payment(decimal amount = 20, string? reference = null, string by = "Dana") => new()
        {
            Id = Guid.NewGuid(), OrganisationId = place.Organisation.Id, CentreId = place.Main.Id, PayerContactId = ((Contact)ana[0]).Id, PaidOn = Dec22, Method = PaymentMethod.Cash,
            Amount = amount, Reference = reference, RecordedAtUtc = At(Dec22, 9), RecordedByName = by,
        };
        FamilyPayment TakenBack(string? by)
        {
            var payment = Payment(30);
            (payment.TakenBackAtUtc, payment.TakenBackByName) = (At(Dec22, 10), by);
            return payment;
        }
        var (stands, gone) = (Payment(), TakenBack("Dana"));
        await SaveAsync(stands, gone);

        // Another organisation finds none of them, whatever it asks for, and can't add to this one's.
        await using (var outsider = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(other.Organisation.Id)))
        {
            Assert.Equal(0, await outsider.FamilyPayments.CountAsync());
            Assert.Equal(0, (await outsider.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM [FamilyPayments]").ToListAsync()).Single());
            Assert.Equal(0, await outsider.Database.ExecuteSqlRawAsync("UPDATE FamilyPayments SET TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Eve' WHERE Id = {0}", stands.Id));
            outsider.Add(Payment(40));
            await Assert.ThrowsAsync<TenantViolationException>(() => outsider.SaveChangesAsync());
        }

        // A payment can only be taken back, once.
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.ForOrganisation(place.Organisation.Id));
        async Task RefusedAsync(string sql, Guid id) => Assert.Equal(51000, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, id))).Number);
        const string takeBack = "UPDATE FamilyPayments SET TakenBackAtUtc = SYSUTCDATETIME(), TakenBackByName = 'Dana' WHERE Id = {0}";
        await RefusedAsync("UPDATE FamilyPayments SET Amount = 1 WHERE Id = {0}", stands.Id);
        await RefusedAsync("UPDATE FamilyPayments SET Reference = 'Another' WHERE Id = {0}", stands.Id);
        await RefusedAsync("DELETE FROM FamilyPayments WHERE Id = {0}", stands.Id);
        await RefusedAsync(takeBack, gone.Id);
        await RefusedAsync("UPDATE FamilyPayments SET TakenBackAtUtc = NULL, TakenBackByName = NULL WHERE Id = {0}", gone.Id);

        // The same one again, one of nothing or of far too much, an empty reference, nobody who recorded it, and one taken back by nobody.
        foreach (var (row, number) in new[]
        {
            (Payment(), 2601), (Payment(0), 547), (Payment(50_000.01m), 547), (Payment(-50_000.01m), 547), (Payment(40, ""), 547), (Payment(40, by: ""), 547), (TakenBack(null), 547),
        })
        {
            await using var fresh = await fixture.OpenDatabaseAsync(TenantScope.System);
            fresh.Add(row);
            var refused = await Assert.ThrowsAsync<DbUpdateException>(() => fresh.SaveChangesAsync());
            Assert.Equal(number, Assert.IsType<SqlException>(refused.InnerException).Number);
        }

        Assert.Equal(1, await db.Database.ExecuteSqlRawAsync(takeBack, stands.Id));
        // Once taken back it no longer stands in the way of the right one.
        await SaveAsync(Payment());
    }
}
