using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Email;

namespace Alaga.Web.Billing;

/// <summary>
/// The emails about an invoice (Alberta plan, tasks 14 and 16), in the language of whoever pays. Each says
/// all that the invoice does, because not every parent has an account to open it with.
/// </summary>
public static class InvoiceEmails
{
    /// <summary>The invoice itself: every line, what to pay by when, and how.</summary>
    /// <param name="hasAccount">Whether they can find their invoices in Alaga.</param>
    /// <param name="link">Where they find them, or null when the app's address isn't set.</param>
    public static EmailMessage Sent(InvoiceRow invoice, string to, bool hasAccount, string? link)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var lines = new List<string>
        {
            Words.Of("Here is invoice {0} from {1} for {2}.", invoice.Number, invoice.CentreName, ClaimCalendar.Name(invoice.Month)),
        };
        foreach (var child in invoice.Lines.GroupBy(l => (l.ChildId, l.ChildName)))
        {
            lines.Add("");
            lines.Add(child.Key.ChildName);
            lines.AddRange(child.Select(l => "  " + Words.Of("{0}: {1}", l.Line.Text, Money.Format(l.Line.Amount))));
        }
        lines.Add("");
        lines.Add(ToPay(invoice));
        if (invoice.HowToPay is { } how)
        {
            lines.Add("");
            lines.Add(how);
        }
        if (hasAccount)
        {
            lines.Add("");
            lines.Add(link is null
                ? Words.Of("All your invoices and what you paid are in Alaga, under My children.")
                : Words.Of("All your invoices and what you paid are in Alaga:"));
        }
        return new EmailMessage(to, invoice.Total > 0
            ? Words.Of("Invoice {0} from {1}: {2} by {3}", invoice.Number, invoice.CentreName, Money.Format(invoice.Total), Dates.Format(invoice.DueOn, "MMMM d"))
            : Words.Of("Invoice {0} from {1}: nothing to pay", invoice.Number, invoice.CentreName),
            string.Join("\n", lines), link);
    }

    /// <summary>That an invoice the family was emailed is cancelled.</summary>
    public static EmailMessage Cancelled(InvoiceRow invoice, string to)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return new EmailMessage(to, CancelledSubject(invoice), string.Join("\n",
            Words.Of("{0} cancelled invoice {1} for {2}, which was {3}.", invoice.CentreName, invoice.Number, ClaimCalendar.Name(invoice.Month), Money.Format(invoice.Total)),
            "",
            Words.Of("There is nothing to pay on it. If another invoice comes for that month, it takes its place.")));
    }

    public static string CancelledSubject(InvoiceRow invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return Words.Of("Invoice {0} from {1} is cancelled", invoice.Number, invoice.CentreName);
    }

    /// <summary>"To pay: $371.25 by January 1, 2027."</summary>
    public static string ToPay(InvoiceRow invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        return invoice.Total switch
        {
            > 0 => Words.Of("To pay: {0} by {1}.", Money.Format(invoice.Total), ClaimCalendar.Day(invoice.DueOn)),
            0 => Words.Of("There is nothing to pay."),
            _ => Words.Of("This is a credit of {0}. There is nothing to pay.", Money.Format(-invoice.Total)),
        };
    }
}
