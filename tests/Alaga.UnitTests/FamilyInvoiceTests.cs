using Alaga.Data.Entities;
using Alaga.Web.Billing;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>Alberta plan, task 16: what a parent reads about their own invoices and payments.</summary>
public class FamilyInvoiceTests
{
    // A Tuesday.
    private static readonly DateOnly Today = new(2027, 1, 12);

    private static readonly DateOnly January = new(2027, 1, 1);

    private static readonly DateOnly February = new(2027, 2, 1);

    private static MyInvoice Invoice(DateOnly dueOn, decimal total, decimal paid, bool isCancelled = false)
    {
        var at = new DateTimeOffset(2026, 12, 22, 17, 0, 0, TimeSpan.Zero);
        var invoice = new InvoiceRow(
            Guid.NewGuid(), Guid.NewGuid(), "Bow Valley", 1, dueOn, Guid.NewGuid(), "Ana Santos", null, new DateOnly(2026, 12, 22), dueOn, total, at, "Olive Owner", null, null,
            isCancelled ? at : null, isCancelled ? "Olive Owner" : null, isCancelled ? "Wrong fee" : null, []);
        return new MyInvoice(invoice, isCancelled ? null : new InvoiceStanding(total, paid, dueOn, Today));
    }

    private static MyAccount Account(decimal balance, params MyInvoice[] invoices) => new(Guid.NewGuid(), "Bow Valley", null, balance, invoices, []);

    [Fact]
    public void AParent_ReadsWhatTheyOwe_AndByWhen()
    {
        void Says(string english, string french, MyAccount account)
        {
            Assert.Equal(english, account.Text);
            Assert.Equal(french, Languages.In(Languages.French, () => account.Text));
        }

        Says("You owe $326.25, to pay by February 1, 2027.", "Vous devez 326,25 $, à payer d'ici le 1er février 2027.",
            Account(326.25m, Invoice(February, 326.25m, 0), Invoice(January, 326.25m, 326.25m)));
        Says("You owe $326.25, overdue since January 1, 2027.", "Vous devez 326,25 $, en retard depuis le 1er janvier 2027.", Account(326.25m, Invoice(January, 326.25m, 0)));
        Says("You owe $552.50, $226.25 of it overdue since January 1, 2027.", "Vous devez 552,50 $, dont 226,25 $ en retard depuis le 1er janvier 2027.",
            Account(552.50m, Invoice(February, 326.25m, 0), Invoice(January, 326.25m, 100)));
        // Two days to pay by: each invoice says its own.
        Says("You owe $371.25.", "Vous devez 371,25 $.", Account(371.25m, Invoice(February, 326.25m, 0), Invoice(new DateOnly(2027, 2, 8), 45, 0)));
        Says("You owe nothing.", "Vous ne devez rien.", Account(0, Invoice(January, 326.25m, 326.25m), Invoice(January, 200, 0, isCancelled: true)));
        Says("You have a credit of $50.00. It goes towards your next invoice.", "Vous avez un crédit de 50,00 $. Il servira à votre prochaine facture.",
            Account(-50, Invoice(January, 326.25m, 326.25m)));
    }

    [Fact]
    public void TheInvoicesEmail_LeadsToTheirPage_WhenTheyHaveAnAccount()
    {
        var invoice = Invoice(February, 326.25m, 0).Invoice with { HowToPay = "E-transfer to pay@bowvalley.test" };
        const string Page = "https://alaga.test/app/family/invoices";

        var withAccount = InvoiceEmails.Sent(invoice, "ana@example.test", hasAccount: true, Page);
        Assert.EndsWith("E-transfer to pay@bowvalley.test\n\nAll your invoices and what you paid are in Alaga:", withAccount.Body, StringComparison.Ordinal);
        Assert.Equal(Page, withAccount.Link);
        Assert.EndsWith("\n\nToutes vos factures et ce que vous avez payé se trouvent dans Alaga :",
            Languages.In(Languages.French, () => InvoiceEmails.Sent(invoice, "ana@example.test", hasAccount: true, Page)).Body, StringComparison.Ordinal);

        // Without the app's address, as in development, it says where to look.
        Assert.EndsWith("\n\nAll your invoices and what you paid are in Alaga, under My children.",
            InvoiceEmails.Sent(invoice, "ana@example.test", hasAccount: true, link: null).Body, StringComparison.Ordinal);

        var without = InvoiceEmails.Sent(invoice, "ana@example.test", hasAccount: false, link: null);
        Assert.EndsWith("E-transfer to pay@bowvalley.test", without.Body, StringComparison.Ordinal);
        Assert.Null(without.Link);
    }
}
