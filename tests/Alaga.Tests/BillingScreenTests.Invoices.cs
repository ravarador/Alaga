using System.Net.Http.Json;
using Alaga.Data.Entities;
using Alaga.Data.Tenancy;
using Alaga.Web.Billing;
using Alaga.Web.Claims;
using Alaga.Web.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using UglyToad.PdfPig;

namespace Alaga.Tests;

/// <summary>
/// Alberta plan, task 14, in a real browser: a Calgary owner sends the month's invoices, cancels a wrong one
/// and sends a new one, and records charges that aren't by the month. Each family's invoice is a PDF only
/// the people who bill them can open.
/// </summary>
public partial class BillingScreenTests
{
    [Fact]
    public async Task TheOwner_SendsTheMonthsInvoices_AndCancelsAWrongOne()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feesinvoices");
        var maya = await AddChildrenAsync(organisation);
        await AddPricesAsync(organisation);
        var (today, _, month) = Now();
        var (name, value) = (ClaimCalendar.Name(month), BillingCalendar.Text(month));
        var (on, due) = (ClaimCalendar.Day(today), ClaimCalendar.Day(InvoiceRules.DefaultDueOn(month, today)));
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing");
        await page.GetByTestId("billing-invoices").ClickAsync();

        // Who can't be billed yet comes first, and that the invoices don't say how to pay.
        await Assertions.Expect(page.GetByTestId("invoices-heading")).ToHaveTextAsync($"Feesinvoices Main: {name}");
        await Assertions.Expect(page.GetByTestId("unbilled").GetByRole(AriaRole.Heading)).ToHaveTextAsync("1 child can't be billed yet");
        await Assertions.Expect(page.GetByTestId("unbilled").GetByRole(AriaRole.Link)).ToHaveAttributeAsync("href", new System.Text.RegularExpressions.Regex($"^/app/billing/children/.+month={value}$"));
        await Assertions.Expect(page.GetByTestId("to-send-summary")).ToHaveTextAsync("2 invoices, $736.25 in all.");
        await Assertions.Expect(page.GetByTestId("draft-payer")).ToHaveTextAsync(["Ada Okafor", "Ana Santos"]);
        await Assertions.Expect(page.GetByTestId("draft-total")).ToHaveTextAsync(["$410.00", "$326.25"]);
        await Assertions.Expect(page.GetByTestId("no-how-to-pay")).ToBeVisibleAsync();
        await page.Locator("#how-to-pay").FillAsync("E-transfer to pay@feesinvoices.test");
        await PressAsync(page, "Save");
        await Assertions.Expect(page.GetByTestId("invoices-status")).ToHaveTextAsync("Saved. The invoices you send from now on say it.");
        await Assertions.Expect(page.GetByTestId("no-how-to-pay")).ToHaveCountAsync(0);

        // One family's, after a question, and once though the button is clicked twice.
        await PressAsync(page, "Send Ana Santos's invoice");
        await Assertions.Expect(page.GetByTestId("send-question")).ToHaveTextAsync($"Email Ana Santos an invoice of $326.25, to pay by {due}?");
        await PressAsync(page, "Not yet");
        await Assertions.Expect(page.GetByTestId("send-question")).ToHaveCountAsync(0);
        await PressAsync(page, "Send Ana Santos's invoice");
        await page.GetByTestId("confirm-send").DblClickAsync();
        await Assertions.Expect(page.GetByTestId("invoices-status")).ToHaveTextAsync("Sent 1 invoice, by email.");
        await Assertions.Expect(page.GetByTestId("draft-payer")).ToHaveTextAsync(["Ada Okafor"]);
        await Assertions.Expect(page.GetByTestId("sent-invoice")).ToHaveTextAsync([$"Invoice 1 Ana Santos $326.25 Pay by {due} {on}, by email"], new() { UseInnerText = true });
        var first = Assert.Single(await EmailsAsync("Feesinvoices Main"));
        Assert.Equal(("ana@example.test", $"Invoice 1 from Feesinvoices Main: $326.25 by {due[..due.IndexOf(',', StringComparison.Ordinal)]}"), (first.To, first.Subject));
        Assert.EndsWith("E-transfer to pay@feesinvoices.test", first.Body, StringComparison.Ordinal);

        // Another fee is recorded since: the page tells, and that invoice is cancelled.
        await using (var db = await fixture.OpenDatabaseAsync(TenantScope.System))
        {
            db.Add(new ChildBilling
            {
                Id = Guid.NewGuid(), OrganisationId = organisation.Id, CentreId = organisation.CentreId, ChildId = maya.Id, StartsOn = month, OwnAmount = 200, Reason = "Staff discount",
                RecordedAtUtc = DateTimeOffset.UtcNow, RecordedByName = "Olive Owner",
            });
            await db.SaveChangesAsync();
        }
        await OpenAsync(page, $"/app/billing/invoices?month={value}");
        await Assertions.Expect(page.GetByTestId("changed").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(
            "Invoice 1: Ana Santos was billed $326.25, and it would be $200.00 now. If that is right, cancel the invoice and send a new one.");
        await page.GetByTestId("changed").GetByRole(AriaRole.Link).ClickAsync();
        await Assertions.Expect(page.GetByTestId("invoice-heading")).ToHaveTextAsync("Invoice 1");
        await Assertions.Expect(page.GetByTestId("invoice-changed")).ToContainTextAsync("It would be $200.00 now");
        await Assertions.Expect(page.GetByTestId("invoice-email")).ToHaveTextAsync($"Sent to ana@example.test on {on}");
        await Assertions.Expect(page.GetByTestId("invoice-total")).ToContainTextAsync("$326.25");
        await PressAsync(page, "Cancel invoice 1");
        await Assertions.Expect(page.GetByTestId("invoice-problem")).ToHaveTextAsync("Enter why it is cancelled.");
        await page.GetByLabel("Why").FillAsync("Wrong fee");
        await PressAsync(page, "Cancel invoice 1");
        await Assertions.Expect(page.GetByTestId("invoice-status")).ToHaveTextAsync("Cancelled, and Ana Santos was told by email. Send a new one from the month's invoices.");
        await Assertions.Expect(page.GetByTestId("invoice-cancelled")).ToHaveTextAsync($"Cancelled by Test Feesinvoices-owner on {on}: Wrong fee");
        await Assertions.Expect(page.GetByTestId("invoice-cancel")).ToHaveCountAsync(0);

        // Both families' at once, with how to pay as it stands in the field, saved or not.
        await page.GetByRole(AriaRole.Link, new() { Name = "← Invoices" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("draft-total")).ToHaveTextAsync(["$410.00", "$200.00"]);
        await page.Locator("#how-to-pay").FillAsync("Cheque to Feesinvoices");
        await PressAsync(page, "Send all 2");
        await Assertions.Expect(page.GetByTestId("send-question")).ToHaveTextAsync($"Send 2 invoices, $610.00 in all, to pay by {due}?");
        await page.GetByTestId("confirm-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("invoices-status")).ToHaveTextAsync("Sent 2 invoices, all by email.");
        await Assertions.Expect(page.GetByTestId("nothing-to-send")).ToHaveTextAsync("Every invoice for this month was sent.");
        await Assertions.Expect(page.GetByTestId("sent-summary")).ToHaveTextAsync("2 invoices, $610.00 in all.");
        await Assertions.Expect(page.GetByTestId("sent-invoice").GetByRole(AriaRole.Rowheader)).ToHaveTextAsync(["Invoice 3", "Invoice 2", "Invoice 1"]);
        await Assertions.Expect(page.GetByTestId("sent-invoice").Last).ToContainTextAsync($"Cancelled on {on}");
        Assert.Equal(["ana@example.test", "ada@example.test", "ana@example.test", "ana@example.test"], (await EmailsAsync("Feesinvoices Main")).Select(m => m.To));

        // The PDF is what the family has, and only the centre's people open it.
        await page.GetByRole(AriaRole.Link, new() { Name = "Invoice 3" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("invoice-how")).ToHaveTextAsync("Cheque to Feesinvoices");
        var link = (await page.GetByTestId("invoice-pdf").GetAttributeAsync("href"))!;
        var pdf = await page.APIRequest.GetAsync(WebUrl(link));
        Assert.Equal((200, "application/pdf", "private, no-store"), (pdf.Status, pdf.Headers["content-type"], pdf.Headers["cache-control"]));
        using (var document = PdfDocument.Open(await pdf.BodyAsync()))
        {
            var text = string.Join(" ", document.GetPage(1).GetWords().Select(w => w.Text));
            Assert.StartsWith("Invoice 3 Feesinvoices Main For Ana Santos", text, StringComparison.Ordinal);
            Assert.Contains("To pay $200.00 Cheque to Feesinvoices", text, StringComparison.Ordinal);
        }
        var toPrint = BillingEndpoints.ToPrintUrl(organisation.CentreId, month);
        // Every family had theirs by email, so there is none to print.
        Assert.Equal(404, (await page.APIRequest.GetAsync(WebUrl(toPrint))).Status);
        var other = await TestAccounts.CreateOrganisationAsync(fixture, "Feesstranger");
        var stranger = await SignedInAsync(other.OwnerEmail);
        Assert.Equal((404, 404), ((await stranger.APIRequest.GetAsync(WebUrl(link))).Status, (await stranger.APIRequest.GetAsync(WebUrl(toPrint))).Status));
        await OpenAsync(stranger, link[..^".pdf".Length]);
        await Assertions.Expect(stranger.GetByTestId("invoice-none")).ToHaveTextAsync("This invoice isn't one of a centre whose families you bill.");
        var educator = await SignedInAsync(await TestAccounts.CreateAccountAsync(fixture, "invoices-educator", Role.Educator, organisation.Id, organisation.CentreId));
        foreach (var path in new[] { link, toPrint, link[..^".pdf".Length] })
        {
            await educator.GotoAsync(WebUrl(path));
            Assert.StartsWith(WebUrl("/app/not-allowed"), educator.Url, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AFieldTripAndALatePickUp_GoOnTheNextInvoice()
    {
        var organisation = await TestAccounts.CreateOrganisationAsync(fixture, "Feescharges");
        await AddChildrenAsync(organisation);
        await AddPricesAsync(organisation, (FeeKind.FieldTrips, "Zoo trip", 25));
        var (today, _, month) = Now();
        var on = ClaimCalendar.Day(today);
        var page = await SignedInAsync(organisation.OwnerEmail);
        await OpenAsync(page, "/app/billing");
        await page.GetByTestId("billing-charges").ClickAsync();
        await Assertions.Expect(page.GetByTestId("charges-heading")).ToHaveTextAsync("Feescharges Main");
        await PressAsync(page, "Add it");
        await Assertions.Expect(page.GetByTestId("charge-problems").GetByRole(AriaRole.Listitem)).ToHaveTextAsync(["Choose what the charge is for.", "Tick each child it is for."]);

        // The trip, for two children whose parents agreed: once, though the button is clicked twice.
        await page.Locator("#charge-for").SelectOptionAsync(new SelectOptionValue { Label = "Zoo trip, $25.00" });
        await page.GetByLabel("Leo Okafor", new() { Exact = true }).CheckAsync();
        await page.GetByLabel("Maya Santos", new() { Exact = true }).CheckAsync();
        await Assertions.Expect(page.GetByLabel("Who agreed for Maya Santos").Locator("option:checked")).ToHaveTextAsync("Ana Santos");
        await page.Locator("#charge-note").FillAsync("Calgary Zoo");
        await page.GetByRole(AriaRole.Button, new() { Name = "Add it for 2 children" }).DblClickAsync();
        await Assertions.Expect(page.GetByTestId("charges-status")).ToHaveTextAsync("Added for 2 children. It goes on their next invoices.");
        await Assertions.Expect(page.GetByTestId("charge")).ToContainTextAsync([
            $"Leo Okafor: Zoo trip: Calgary Zoo, {on}, $25.00 Ada Okafor agreed on {on}. Recorded by Test Feescharges-owner.", $"Maya Santos: Zoo trip: Calgary Zoo, {on}, $25.00"]);

        // A late pick-up has an amount of its own. Leo's trip is taken back: he was away.
        await page.Locator("#charge-for").SelectOptionAsync(new SelectOptionValue { Label = "Late pick-up" });
        await page.Locator("#charge-amount").FillAsync("20");
        await page.GetByLabel("Maya Santos", new() { Exact = true }).CheckAsync();
        await PressAsync(page, "Add it");
        await Assertions.Expect(page.GetByTestId("charges-status")).ToHaveTextAsync("Added for Maya Santos. It goes on their next invoice.");
        await page.GetByTestId("charge").First.GetByRole(AriaRole.Button).ClickAsync();
        await page.GetByTestId("charge").First.GetByTestId("confirm-remove").ClickAsync();
        await Assertions.Expect(page.GetByTestId("charges-status")).ToHaveTextAsync($"Removed: Leo Okafor: Zoo trip: Calgary Zoo, {on}, $25.00");
        await Assertions.Expect(page.GetByTestId("charge")).ToHaveCountAsync(2);

        // They wait on her fees page, then are on the invoice, and no longer wait.
        await page.GetByRole(AriaRole.Link, new() { Name = "Children's fees" }).ClickAsync();
        await page.GetByTestId("children-fees").GetByRole(AriaRole.Link, new() { Name = "Maya Santos" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-charges").GetByRole(AriaRole.Listitem)).ToHaveTextAsync([$"Zoo trip: Calgary Zoo, {on}, $25.00", $"Late pick-up, {on}, $20.00"]);
        await OpenAsync(page, "/app/billing/invoices");
        var anas = page.GetByTestId("draft").Filter(new() { HasText = "Ana Santos" });
        await Assertions.Expect(anas.GetByTestId("invoice-line")).ToHaveTextAsync(
            ["Full time: 100 hours a month or more $326.25", $"Zoo trip: Calgary Zoo, {on} $25.00", $"Late pick-up, {on} $20.00"], new() { UseInnerText = true });
        await Assertions.Expect(anas.GetByTestId("draft-total")).ToHaveTextAsync("$371.25");
        await PressAsync(page, "Send Ana Santos's invoice");
        await page.GetByTestId("confirm-send").ClickAsync();
        await Assertions.Expect(page.GetByTestId("invoices-status")).ToHaveTextAsync("Sent 1 invoice, by email.");
        await page.GetByRole(AriaRole.Link, new() { Name = "One-time charges" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("charges-none")).ToBeVisibleAsync();
        await Assertions.Expect(page.GetByTestId("billed-charge").GetByRole(AriaRole.Link)).ToHaveTextAsync(["Invoice 1", "Invoice 1"]);
        await OpenAsync(page, "/app/billing/children");
        await page.GetByTestId("children-fees").GetByRole(AriaRole.Link, new() { Name = "Maya Santos" }).ClickAsync();
        await Assertions.Expect(page.GetByTestId("child-invoice")).ToHaveTextAsync($"Invoice 1: {ClaimCalendar.Name(month)}, Ana Santos, $371.25");
        await Assertions.Expect(page.GetByTestId("child-charges")).ToHaveCountAsync(0);

        // From there, a charge for her: she is ticked.
        await page.GetByTestId("child-add-charge").ClickAsync();
        await Assertions.Expect(page.GetByLabel("Maya Santos", new() { Exact = true })).ToBeCheckedAsync();
        await Assertions.Expect(page.GetByLabel("Leo Okafor", new() { Exact = true })).Not.ToBeCheckedAsync();
    }

    /// <summary>The emails sent about a centre, newest first.</summary>
    private async Task<List<EmailMessage>> EmailsAsync(string centre)
    {
        using var http = new HttpClient { BaseAddress = fixture.App.GetEndpoint("web", "https") };
        return [.. (await http.GetFromJsonAsync<List<EmailMessage>>("/dev/outbox.json") ?? []).Where(m => m.Subject.Contains(centre, StringComparison.Ordinal))];
    }
}
