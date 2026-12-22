using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Billing;
using Alaga.Web.Claims;
using Alaga.Web.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 16, in a real browser: a parent finds on their own page what they owe, each invoice
/// with its PDF, and what they paid, in English and in French. Another family's parent finds none of it.
/// </summary>
public partial class BillingScreenTests
{
    [Fact]
    public async Task AParent_FindsTheirInvoices_AndWhatTheyPaid()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feesfamily");
        await AddChildrenAsync(organisation);
        var (today, thisMonth, _) = Now();
        var invoice = await AddInvoiceAsync(organisation, 1, "Maya", thisMonth, today.AddDays(-1), 326.25m);
        var leos = await AddInvoiceAsync(organisation, 2, "Leo", thisMonth, today, 410);
        var (month, late) = (ClaimCalendar.Name(thisMonth), ClaimCalendar.Day(today.AddDays(-1)));
        // Ana pays for Maya. Bo's Ivy has no invoice.
        var ana = await AddParentAsync(organisation, "Ana Santos", "feesfamily-ana");
        var bo = await AddParentAsync(organisation, "Bo Chen", "feesfamily-bo");
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        await db.Centres.Where(c => c.Id == organisation.CentreId).ExecuteUpdateAsync(s => s.SetProperty(c => c.HowToPay, "E-transfer to pay@bowvalley.test\nQuestions: 403-555-0199"));

        var page = await SignedInAsync(ana);
        await page.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(page.GetByTestId("family-invoices")).ToHaveTextAsync($"Invoices: You owe $326.25, overdue since {late}.");
        await page.GetByTestId("family-invoices").GetByRole(AriaRole.Link).ClickAsync();
        await page.WaitForURLAsync(WebUrl("/app/family/invoices"));

        await Assertions.Expect(page.GetByTestId("family-balance")).ToHaveTextAsync($"You owe $326.25, overdue since {late}.");
        await Assertions.Expect(page.GetByTestId("family-how-to-pay")).ToHaveTextAsync("E-transfer to pay@bowvalley.test Questions: 403-555-0199");
        await Assertions.Expect(page.GetByTestId("family-invoice")).ToHaveTextAsync([$"Invoice 1, {month} $326.25 $326.25 overdue since {late}"], new() { UseInnerText = true });
        await Assertions.Expect(page.GetByTestId("family-no-payments")).ToBeVisibleAsync();

        // The centre records what she paid.
        db.Add(new FamilyPayment
        {
            Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, PayerContactId = invoice.PayerContactId, PaidOn = today, Method = PaymentMethod.ETransfer, Amount = 376.25m,
            Reference = "CA3x7", RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Olive Owner",
        });
        await db.SaveChangesAsync();
        await page.ReloadAsync();
        await Assertions.Expect(page.GetByTestId("family-balance")).ToHaveTextAsync("You have a credit of $50.00. It goes towards your next invoice.");
        await Assertions.Expect(page.GetByTestId("family-how-to-pay")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByTestId("family-invoice")).ToHaveTextAsync([$"Invoice 1, {month} $326.25 Paid"], new() { UseInnerText = true });
        await Assertions.Expect(page.GetByTestId("family-payment")).ToHaveTextAsync([$"{ClaimCalendar.Day(today)} $376.25 E-transfer, CA3x7"], new() { UseInnerText = true });

        // On a phone nothing is wider than the page.
        await page.SetViewportSizeAsync(390, 844);
        Assert.True(await page.EvaluateAsync<bool>("() => { const main = document.querySelector('main'); return main.scrollWidth <= main.clientWidth; }"));

        // Her invoice, and its PDF, which no shared cache may keep.
        await page.GetByTestId("family-invoice").GetByRole(AriaRole.Link).ClickAsync();
        await page.WaitForURLAsync(WebUrl($"/app/family/invoices/{invoice.Id}"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("Invoice 1");
        await Assertions.Expect(page.GetByTestId("family-invoice-standing")).ToHaveTextAsync("Paid");
        await Assertions.Expect(page.GetByTestId("invoice-child")).ToHaveTextAsync("Maya Santos");
        await Assertions.Expect(page.GetByTestId("invoice-total")).ToHaveTextAsync("$326.25");
        var link = WebUrl("/" + await page.GetByTestId("family-invoice-pdf").GetAttributeAsync("href"));
        var pdf = await page.APIRequest.GetAsync(link);
        Assert.Equal((200, "application/pdf", "private, no-store"), (pdf.Status, pdf.Headers["content-type"], pdf.Headers["cache-control"]));

        // Another family's isn't hers, and hers isn't theirs.
        await page.GotoAsync(WebUrl($"/app/family/invoices/{leos.Id}"));
        await Assertions.Expect(page.GetByTestId("family-invoice-none")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("main")).Not.ToContainTextAsync("Leo");
        Assert.Equal(404, (await page.APIRequest.GetAsync(WebUrl(FamilyInvoiceService.PdfUrl(leos.Id)))).Status);
        var other = await SignedInAsync(bo);
        await other.GotoAsync(WebUrl("/app/family"));
        await Assertions.Expect(other.GetByTestId("family-child")).ToHaveCountAsync(1);
        await Assertions.Expect(other.GetByTestId("family-invoices")).ToHaveCountAsync(0);
        await other.GotoAsync(WebUrl("/app/family/invoices"));
        await Assertions.Expect(other.GetByTestId("family-no-invoices")).ToHaveTextAsync("No centre has sent you an invoice here yet.");
        Assert.Equal(404, (await other.APIRequest.GetAsync(link)).Status);

        // A billing admin's own address for it isn't a parent's.
        await page.GotoAsync(WebUrl($"/app/billing/invoices/{invoice.Id}"));
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/app/not-allowed");

        // In French.
        await db.Users.Where(u => u.Email == ana).ExecuteUpdateAsync(s => s.SetProperty(u => u.Language, Languages.French));
        var french = await SignedInAsync(ana);
        await french.GotoAsync(WebUrl("/app/family/invoices"));
        await Assertions.Expect(french.Locator("h1")).ToHaveTextAsync("Factures");
        await Assertions.Expect(french.GetByTestId("family-balance")).ToHaveTextAsync("Vous avez un crédit de 50,00 $. Il servira à votre prochaine facture.");
        await Assertions.Expect(french.GetByTestId("family-payment")).ToContainTextAsync("Virement Interac, CA3x7");
    }

    /// <summary>An account for a parent whose contact the centre has already, linked as accepting an invitation does.</summary>
    private async Task<string> AddParentAsync(TestOrganisation organisation, string contact, string name)
    {
        var email = await TestAccounts.CreateAccountAsync(fixture, name, Role.Parent, organisation.Id, organisation.CentreId);
        await using var db = await fixture.OpenDatabaseAsync(TenantScope.System);
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        Assert.Equal(1, await db.Contacts.Where(c => c.OrganisationId == organisation.Id && c.FullName == contact).ExecuteUpdateAsync(s => s.SetProperty(c => c.UserId, userId)));
        return email;
    }
}
