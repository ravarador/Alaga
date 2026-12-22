using Alaga.Ratios.Localization;
using Alaga.Web.Claims;
using Alaga.Web.Incidents;
using SkiaSharp;

namespace Alaga.Web.Billing;

/// <summary>
/// Draws invoices as a PDF (Alberta plan, task 14): US Letter, each invoice starting its own page with its
/// own page numbers, a child at a time, and the amounts under one another at the right. The words are laid
/// out first (<see cref="Pages"/>), so a test can read them. The font is the app's, as in its other PDFs.
/// </summary>
public static class InvoicePdfMaker
{
    public const float PageWidth = 612;

    public const float PageHeight = 792;

    private const float Margin = 54;
    private const float Right = PageWidth - Margin;
    private const float ContentWidth = PageWidth - (2 * Margin);
    private const float FooterHeight = 30;

    /// <summary>Kept free for the amounts, so that a long name never runs into one.</summary>
    private const float AmountWidth = 90;

    private const float LabelWidth = 90;

    /// <summary>How a piece of text looks.</summary>
    public enum Look
    {
        Title,
        Centre,
        Label,
        Text,
        Child,
        Total,

        /// <summary>That the invoice is cancelled: dark red and bold.</summary>
        Warning,
        Small,
    }

    /// <summary>One line of text, where it goes on its page. An amount ends at <paramref name="X"/>.</summary>
    public sealed record Piece(string Text, Look Look, float X, float Y, bool IsAmount = false);

    /// <summary>A page: its text, and the lines across it.</summary>
    public sealed record Page(int InvoiceNumber, int Number, int Of, IReadOnlyList<Piece> Pieces, IReadOnlyList<float> Rules);

    /// <summary>The invoices laid out, one after another.</summary>
    public static IReadOnlyList<Page> Pages(IEnumerable<InvoiceRow> invoices) => [.. invoices.SelectMany(PagesOf)];

    /// <summary>The PDF file.</summary>
    public static byte[] Make(IReadOnlyList<InvoiceRow> invoices)
    {
        ArgumentNullException.ThrowIfNull(invoices);
        var pages = Pages(invoices);
        var made = invoices.Max(i => i.CancelledAtUtc ?? i.IssuedAtUtc).UtcDateTime;
        using var output = new MemoryStream();
        using (var stream = new SKManagedWStream(output))
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = invoices.Count == 1 ? Words.Of("Invoice {0}", invoices[0].Number) : Words.Of("Invoices for {0}", ClaimCalendar.Name(invoices[0].Month)),
            Author = invoices[0].CentreName,
            Creator = "Alaga",
            Producer = "Alaga",
            Creation = made,
            Modified = made,
        }))
        using (var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true })
        using (var grey = new SKPaint { Color = new SKColor(0x59, 0x63, 0x6e), IsAntialias = true })
        using (var red = new SKPaint { Color = new SKColor(0x82, 0x07, 0x1e), IsAntialias = true })
        using (var rule = new SKPaint { Color = new SKColor(0xaf, 0xb8, 0xc1), StrokeWidth = 0.75f, IsStroke = true, IsAntialias = true })
        {
            foreach (var page in pages)
            {
                var canvas = document.BeginPage(PageWidth, PageHeight);
                foreach (var y in page.Rules)
                {
                    canvas.DrawLine(Margin, y, Right, y, rule);
                }
                foreach (var piece in page.Pieces)
                {
                    using var font = FontFor(piece.Look);
                    canvas.DrawText(piece.Text, piece.X, piece.Y, piece.IsAmount ? SKTextAlign.Right : SKTextAlign.Left, font, piece.Look switch
                    {
                        Look.Label or Look.Small => grey,
                        Look.Warning => red,
                        _ => ink,
                    });
                }
                document.EndPage();
            }
            document.Close();
        }
        return output.ToArray();
    }

    private static List<Page> PagesOf(InvoiceRow invoice)
    {
        var pages = new List<(List<Piece> Pieces, List<float> Rules)>();
        var y = 0f;
        void NewPage()
        {
            pages.Add(([], []));
            y = Margin;
        }
        NewPage();

        // Text down the page from a left edge, wrapped before the right one, with an amount beside its first line.
        void Add(Look look, string text, float left = Margin, float right = Right, string? amount = null)
        {
            using var font = FontFor(look);
            foreach (var line in IncidentPdfMaker.Wrap(text, font, right - left))
            {
                if (y + HeightOf(look) > PageHeight - Margin - FooterHeight)
                {
                    NewPage();
                }
                y += HeightOf(look);
                pages[^1].Pieces.Add(new Piece(line, look, left, y));
                if (amount is not null)
                {
                    pages[^1].Pieces.Add(new Piece(amount, look, Right, y, IsAmount: true));
                    amount = null;
                }
            }
        }
        void Labelled(string label, string text)
        {
            Add(Look.Label, label);
            y -= HeightOf(Look.Label);
            Add(Look.Text, text, Margin + LabelWidth);
        }
        // Keeps a few lines together: a child's name with their first line, and the total with its own.
        void Together(float height)
        {
            if (y + height > PageHeight - Margin - FooterHeight)
            {
                NewPage();
            }
        }

        Add(Look.Title, Words.Of("Invoice {0}", invoice.Number));
        y += 2;
        Add(Look.Centre, invoice.CentreName);
        if (invoice.IsCancelled)
        {
            y += 8;
            Add(Look.Warning, Words.Of("Cancelled. There is nothing to pay on this invoice."));
        }
        y += 14;
        Labelled(Words.Of("[invoice] For"), invoice.PayerName);
        Labelled(Words.Of("Month"), ClaimCalendar.Name(invoice.Month));
        Labelled(Words.Of("[invoice] Date"), ClaimCalendar.Day(invoice.IssuedOn));
        if (invoice is { Total: > 0, IsCancelled: false })
        {
            Labelled(Words.Of("Pay by"), ClaimCalendar.Day(invoice.DueOn));
        }
        foreach (var child in invoice.Lines.GroupBy(l => (l.ChildId, l.ChildName)))
        {
            y += 16;
            Together(HeightOf(Look.Child) + HeightOf(Look.Text) + 6);
            Add(Look.Child, child.Key.ChildName);
            y += 5;
            pages[^1].Rules.Add(y);
            foreach (var row in child)
            {
                y += 2;
                Add(Look.Text, row.Line.Text, right: Right - AmountWidth, amount: Money.Format(row.Line.Amount));
            }
        }
        y += 12;
        Together(HeightOf(Look.Total) + 10);
        pages[^1].Rules.Add(y);
        y += 5;
        Add(Look.Total, invoice.Total < 0 ? Words.Of("Credit") : Words.Of("To pay"), right: Right - AmountWidth, amount: Money.Format(Math.Abs(invoice.Total)));
        if (invoice.HowToPay is { } how)
        {
            y += 22;
            Add(Look.Text, how);
        }

        return [.. pages.Select((page, i) =>
        {
            page.Pieces.Add(new Piece(
                Words.Of("{0}, page {1} of {2}", Words.Of("{0}, invoice {1}", invoice.CentreName, invoice.Number), i + 1, pages.Count), Look.Small, Margin, PageHeight - Margin + 12));
            return new Page(invoice.Number, i + 1, pages.Count, page.Pieces, page.Rules);
        })];
    }

    /// <summary>The font for a piece of text, with exact widths as in the other PDFs.</summary>
    public static SKFont FontFor(Look look) => look switch
    {
        Look.Title => IncidentPdfMaker.FontOf(bold: true, 22),
        Look.Centre => IncidentPdfMaker.FontOf(bold: false, 13),
        Look.Child or Look.Warning => IncidentPdfMaker.FontOf(bold: true, 11.5f),
        Look.Total => IncidentPdfMaker.FontOf(bold: true, 13),
        Look.Small => IncidentPdfMaker.FontOf(bold: false, 8.5f),
        _ => IncidentPdfMaker.FontOf(bold: false, 11),
    };

    private static float HeightOf(Look look) => look switch
    {
        Look.Title => 26,
        Look.Centre or Look.Total => 17,
        Look.Small => 11,
        _ => 15,
    };
}
