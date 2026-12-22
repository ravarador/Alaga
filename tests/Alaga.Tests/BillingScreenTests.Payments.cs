using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Billing;
using Alaga.Web.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 15, in a real browser: a Calgary owner records what families paid, sees who still owes
/// and since when, gives money back, takes back a payment recorded by mistake, and downloads the record of
/// fees the province asks for.
/// </summary>
public partial class BillingScreenTests
{
    [Fact]
    public async Task TheOwner_RecordsWhatFamiliesPaid_AndSeesWhatIsStillOwed()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feespaid");
        await AddChildrenAsync(organisation);
        await AddPricesAsync(organisation);
        var (today, thisMonth, _) = Now();
        // Ana's was due yesterday, and Ada's is due today.
        var invoice = await AddInvoiceAsync(organisation, 1, "Maya", thisMonth, today.AddDays(-1), 326.25m);
        await AddInvoiceAsync(organisation, 2, "Leo", thisMonth, today, 410);
        var (on, late) = (ClaimCalendar.Day(today), ClaimCalendar.Day(today.AddDays(-1)));
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing");
        await page.GetByTestId("billing-payments").ClickAsync();

        await Assertions.Expect(page.GetByTestId("payments-heading")).ToHaveTextAsync("Feespaid Main");
        await Assertions.Expect(page.GetByTestId("owed-summary")).ToHaveTextAsync("2 people owe $736.25 in all, $326.25 of it overdue.");
        await Assertions.Expect(page.GetByTestId("owing")).ToHaveTextAsync(
            [$"Ana Santos Maya Santos $326.25 overdue since {late}", "Ada Okafor Leo Okafor $410.00"], new() { UseInnerText = true });
        await Assertions.Expect(page.GetByTestId("no-payments")).ToBeVisibleAsync();
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("payment-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Choose who paid.", "Enter the amount.", "Choose how it was paid."]);

        // What she owes is filled in. She paid less, and it is recorded once though the button is clicked twice.
        await page.Locator("#payment-from").SelectOptionAsync(new SelectOptionValue { Label = "Ana Santos (Maya Santos)" });
        await Assertions.Expect(page.GetByTestId("payment-owes")).ToHaveTextAsync($"Ana Santos owes $326.25, overdue since {late}.");
        await Assertions.Expect(page.Locator("#payment-amount")).ToHaveValueAsync("326.25");
        await page.Locator("#payment-amount").FillAsync("300");
        await page.Locator("#payment-method").SelectOptionAsync(new SelectOptionValue { Label = "E-transfer" });
        await page.Locator("#payment-reference").FillAsync("CA3x7");
        await page.GetByRole(AriaRole.Button, new() { Name = "Record it", Exact = true }).DblClickAsync();
        await Assertions.Expect(page.GetByTestId("payments-status")).ToHaveTextAsync($"Recorded: $300.00 from Ana Santos, {on}. Ana Santos owes $26.25, overdue since {late}.");
        await Assertions.Expect(page.GetByTestId("payment")).ToHaveCountAsync(1);
        await Assertions.Expect(page.GetByTestId("payment")).ToContainTextAsync(["E-transfer, CA3x7"]);
        await Assertions.Expect(page.Locator("#payment-from")).ToHaveValueAsync("");

        // The next one: the day and the way stay. She pays too much, which is a credit for later.
        await page.Locator("#payment-from").SelectOptionAsync(new SelectOptionValue { Label = "Ana Santos (Maya Santos)" });
        await Assertions.Expect(page.Locator("#payment-amount")).ToHaveValueAsync("26.25");
        await page.Locator("#payment-amount").FillAsync("76.25");
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("payments-status")).ToHaveTextAsync($"Recorded: $76.25 from Ana Santos, {on}. Ana Santos has a credit of $50.00.");
        await Assertions.Expect(page.GetByTestId("owed-summary")).ToHaveTextAsync("1 person owes $410.00.");
        await Assertions.Expect(page.GetByTestId("owing")).ToHaveCountAsync(1);
        await page.GetByTestId("owe-nothing").Locator("summary").ClickAsync();
        await Assertions.Expect(page.GetByTestId("owe-nothing").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Ana Santos (Maya Santos), credit of $50.00", "Bo Chen (Ivy Chen)"]);

        // Her own page has every invoice and payment, and gives back what is hers.
        await page.GetByTestId("owe-nothing").GetByRole(AriaRole.Link, new() { Name = "Ana Santos" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("account-name")).ToHaveTextAsync("Ana Santos");
        await Assertions.Expect(page.GetByTestId("account-balance")).ToHaveTextAsync("Ana Santos has a credit of $50.00.");
        await Assertions.Expect(page.GetByTestId("account-children")).ToHaveTextAsync("Maya Santos");
        await Assertions.Expect(page.GetByTestId("account-invoice")).ToHaveTextAsync([$"Invoice 1 {ClaimCalendar.Name(thisMonth)} $326.25 Paid"], new() { UseInnerText = true });
        await page.Locator("#payment-what").SelectOptionAsync(new SelectOptionValue { Label = "Money given back" });
        await Assertions.Expect(page.Locator("#payment-amount")).ToHaveValueAsync("50.00");
        await page.Locator("#payment-amount").FillAsync("60");
        await page.Locator("#payment-method").SelectOptionAsync(new SelectOptionValue { Label = "Cheque" });
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("payment-problems")).ToHaveTextAsync("They have a credit of $50.00, so no more than that can be given back.");
        await page.Locator("#payment-amount").FillAsync("50");
        await PressAsync(page, "Record it");
        await Assertions.Expect(page.GetByTestId("account-status")).ToHaveTextAsync($"Recorded: $50.00 given back to Ana Santos, {on}.");
        await Assertions.Expect(page.GetByTestId("account-balance")).ToHaveTextAsync("Ana Santos owes nothing.");
        await Assertions.Expect(page.Locator("#payment-what")).ToHaveCountAsync(0);

        // The first was recorded by mistake.
        await page.GetByRole(AriaRole.Button, new() { Name = $"Remove $300.00 from Ana Santos, {on}", Exact = true }).ClickAsync();
        await page.GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("account-status")).ToHaveTextAsync($"Removed: $300.00 from Ana Santos, {on}");
        await Assertions.Expect(page.GetByTestId("account-balance")).ToHaveTextAsync($"Ana Santos owes $300.00, overdue since {late}.");
        await Assertions.Expect(page.GetByTestId("payment")).ToHaveCountAsync(2);

        // The invoice says what is left of it, here and among the month's, and that what was paid stays if it is cancelled.
        await page.GetByRole(AriaRole.Link, new() { Name = "Invoice 1" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("invoice-standing")).ToHaveTextAsync($"$300.00 overdue since {late}");
        await Assertions.Expect(page.GetByTestId("invoice-cancel")).ToContainTextAsync("What was paid for it stays on their account, for their other invoices.");
        await page.GetByRole(AriaRole.Link, new() { Name = "← Invoices" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("sent-summary")).ToContainTextAsync("2 invoices, $736.25 in all. Still owed: $710.00.");
        await Assertions.Expect(page.GetByTestId("sent-invoice").Last).ToContainTextAsync($"$300.00 overdue since {late}");
        await OpenAsync(page, $"/app/billing/invoices/{invoice.Id}");
        await page.GetByTestId("invoice-payer").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(page.GetByTestId("account-name")).ToHaveTextAsync("Ana Santos");

        // In French, with the account found from the address alone.
        await page.GetByTestId("language-choice").ClickAsync();
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("lang", "fr");
        await OpenAsync(page, new Uri(page.Url).AbsolutePath);
        await Assertions.Expect(page.GetByTestId("account-balance")).ToContainTextAsync("Ana Santos doit 300,00 $, en retard depuis le ");
        await OpenAsync(page, "/app/billing/payments");
        await Assertions.Expect(page.GetByTestId("owed-summary")).ToHaveTextAsync("2 personnes doivent 710,00 $ au total, dont 300,00 $ en retard.");

        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var recorded = await db.FamilyPayments.Where(p => p.OrganisationId == organisation.Id).OrderBy(p => p.RecordedAtUtc).ToListAsync();
        Assert.Equal([(300m, true), (76.25m, false), (-50m, false)], recorded.Select(p => (p.Amount, p.TakenBackAtUtc is not null)));
    }

    [Fact]
    public async Task TheRecordOfFees_IsForTheOwnerAndDirector()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feesrecord");
        await AddChildrenAsync(organisation);
        await AddPricesAsync(organisation);
        var (today, thisMonth, _) = Now();
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing/payments");
        await Assertions.Expect(page.GetByTestId("owed-summary")).ToHaveTextAsync("Nobody owes anything.");
        await Assertions.Expect(page.GetByTestId("record-none")).ToHaveTextAsync("Once you send an invoice, you can download the record here.");

        var first = thisMonth.AddMonths(-13);
        await AddInvoiceAsync(organisation, 1, "Maya", first, first, 300);
        await AddInvoiceAsync(organisation, 2, "Maya", thisMonth, today, 326.25m);
        await OpenAsync(page, "/app/billing/payments");

        // The last twelve months to begin with, and no more than that.
        await Assertions.Expect(page.Locator("#record-from")).ToHaveValueAsync(BillingCalendar.Text(thisMonth.AddMonths(-11)));
        await Assertions.Expect(page.Locator("#record-to")).ToHaveValueAsync(BillingCalendar.Text(thisMonth));
        await page.Locator("#record-from").SelectOptionAsync(BillingCalendar.Text(first));
        await Assertions.Expect(page.GetByTestId("record-too-long")).ToHaveTextAsync("Choose at most 12 months, the earlier one first.");
        await page.Locator("#record-from").SelectOptionAsync(BillingCalendar.Text(thisMonth));
        var link = (await page.GetByTestId("record-download").GetAttributeAsync("href"))!;
        Assert.Equal(BillingEndpoints.FeeRecordUrl(organisation.CentreId, thisMonth, thisMonth), link);
        var download = await page.RunAndWaitForDownloadAsync(() => page.GetByTestId("record-download").ClickAsync());
        Assert.Equal($"fees-feesrecord-main-{BillingCalendar.Text(thisMonth)}-to-{BillingCalendar.Text(thisMonth)}.csv", download.SuggestedFilename);
        var file = await page.APIRequest.GetAsync(WebUrl(link));
        Assert.Equal((200, "text/csv; charset=utf-8", "private, no-store"), (file.Status, file.Headers["content-type"], file.Headers["cache-control"]));
        var lines = (await file.TextAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["Child", "Ivy Chen", "Leo Okafor", "Maya Santos"], lines.Select(l => l.Split(',')[1]));
        Assert.Contains(",326.25,0.00,Ana Santos,2,", lines[3], StringComparison.Ordinal);

        // A billing admin has the payments and not the record, which has birth dates and phone numbers.
        var admin = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "record-admin", Role.BillingAdmin, organisation.Id, null));
        await OpenAsync(admin, "/app/billing/payments");
        await Assertions.Expect(admin.GetByTestId("owing")).ToHaveCountAsync(1);
        await Assertions.Expect(admin.GetByTestId("fee-record")).ToHaveCountAsync(0);
        Assert.Equal(404, (await admin.APIRequest.GetAsync(WebUrl(link))).Status);
        var other = await TestAccounts.CreateOrganisationAsync(fixture, "Feesrecordstranger");
        var stranger = await SignedInAsync(other.OwnerEmail);
        Assert.Equal(404, (await stranger.APIRequest.GetAsync(WebUrl(link))).Status);
        foreach (var wrong in new[] { "&from=2026-13", "&from=soon", "&from=2020-01" })
        {
            Assert.Equal(404, (await page.APIRequest.GetAsync(WebUrl($"/app/billing/payments/record.csv?centre={organisation.CentreId}{wrong}&to={BillingCalendar.Text(thisMonth)}"))).Status);
        }
        var educator = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "record-educator", Role.Educator, organisation.Id, organisation.CentreId));
        await educator.GotoAsync(WebUrl(link));
        Assert.StartsWith(WebUrl("/app/not-allowed"), educator.Url, StringComparison.Ordinal);
    }

    /// <summary>An invoice for a child's care, sent to their parent the day it was due.</summary>
    private async Task<Invoice> AddInvoiceAsync(TestOrganisation organisation, int number, string child, DateOnly month, DateOnly dueOn, decimal amount)
    {
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var link = await db.ChildContacts.Include(l => l.Child).Include(l => l.Contact).SingleAsync(l => l.OrganisationId == organisation.Id && l.Child.FirstName == child);
        var invoice = new Invoice
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, Number = number, Month = month, PayerContactId = link.ContactId, PayerName = link.Contact.FullName,
            CentreName = "Main", IssuedOn = dueOn, DueOn = dueOn, Total = amount, IssuedAtUtc = DateTimeOffset.UtcNow, IssuedByName = "Olive Owner",
        };
        var line = new BillLine(BillLineKind.Care, amount, FeeKind.FullTime);
        db.AddRange(invoice, new InvoiceLine
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, InvoiceId = invoice.Id, Position = 1, ChildId = link.ChildId, ChildName = $"{link.Child.FirstName} {link.Child.LastName}",
            Kind = line.Kind, Fee = line.Fee, Amount = amount, BilledFor = InvoiceLineRow.KeyOf(line, organisation.CentreId, link.ChildId, month),
        });
        await db.SaveChangesAsync();
        return invoice;
    }
}
