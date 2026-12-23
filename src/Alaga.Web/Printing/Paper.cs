using Alaga.Ratios.Localization;
using Alaga.Shared;
using Alaga.Web.Incidents;
using SkiaSharp;

namespace Alaga.Web.Printing;

/// <summary>How a piece of text looks on a plain page.</summary>
public enum Look
{
    Title,
    Heading,
    Strong,
    Text,
    Small,

    /// <summary>As large as a heading, for a sheet that is read on a wall.</summary>
    Large,
}

/// <summary>One line of text, where it goes on its page.</summary>
public sealed record PaperPiece(string Text, Look Look, float X, float Y);

/// <summary>A line to write on, or between rows.</summary>
public sealed record PaperLine(float X, float Y, float Length);

/// <summary>A page: its text, its lines, and the boxes to tick, each by its left and bottom.</summary>
public sealed record PaperPage(IReadOnlyList<PaperPiece> Pieces, IReadOnlyList<PaperLine> Lines, IReadOnlyList<(float X, float Y)> Boxes);

/// <summary>
/// Plain pages in US Letter, for what a centre prints and keeps: an outing's consents (gaps in the plan,
/// task 5) and a child's individualized plan (task 6). It lays out one line under another and starts a
/// page when one is full. The words are laid out before anything is drawn, so a test can read them.
/// </summary>
public sealed class Paper
{
    public const float PageWidth = 612;

    public const float PageHeight = 792;

    public const float Margin = 54;

    public const float Width = PageWidth - (2 * Margin);

    private const float Bottom = PageHeight - Margin - 24;

    private readonly List<(List<PaperPiece> Pieces, List<PaperLine> Lines, List<(float X, float Y)> Boxes)> pages = [([], [], [])];
    private float y = Margin;

    public void NewPage()
    {
        pages.Add(([], [], []));
        y = Margin;
    }

    public void Space(float height) => y += height;

    public void Add(Look look, string text, float x = Margin, float width = Width)
    {
        foreach (var line in Lines(look, text, width))
        {
            Room(HeightOf(look));
            Put(look, line, x);
            y += HeightOf(look);
        }
    }

    /// <summary>Headings, each with its text beside it.</summary>
    public void AddParts(IEnumerable<(string Heading, string Text)> parts, float headings = 130)
    {
        ArgumentNullException.ThrowIfNull(parts);
        foreach (var (heading, text) in parts)
        {
            var left = Lines(Look.Strong, heading, headings - 8);
            var right = Lines(Look.Text, text, Width - headings);
            for (var i = 0; i < Math.Max(left.Count, right.Count); i++)
            {
                Room(HeightOf(Look.Text));
                if (i < left.Count)
                {
                    Put(Look.Strong, left[i], Margin);
                }
                if (i < right.Count)
                {
                    Put(Look.Text, right[i], Margin + headings);
                }
                y += HeightOf(Look.Text);
            }
            y += 3;
        }
    }

    /// <summary>A row of a list under a line, kept on one page. Each row may have more rows of its own under it.</summary>
    /// <param name="columns">How wide each column is.</param>
    public void AddRow(IReadOnlyList<(Look Look, string Text)[]> rows, IReadOnlyList<float> columns)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(columns);
        var laid = rows.Select(cells => cells.Select((c, column) => (c.Look, Lines: Lines(c.Look, c.Text, columns[column] - 8))).ToList()).ToList();
        static float Height(List<(Look Look, List<string> Lines)> cells) => cells.Max(c => c.Lines.Count * HeightOf(c.Look));
        Room(laid.Sum(Height) + 8);
        pages[^1].Lines.Add(new PaperLine(Margin, y, Width));
        y += 4;
        foreach (var cells in laid)
        {
            var top = y;
            for (var column = 0; column < cells.Count; column++)
            {
                y = top;
                foreach (var line in cells[column].Lines)
                {
                    Put(cells[column].Look, line, Margin + columns.Take(column).Sum());
                    y += HeightOf(cells[column].Look);
                }
            }
            y = top + Height(cells);
        }
        y += 4;
    }

    /// <summary>A box to tick, with what ticking it says.</summary>
    public void AddChoice(string text)
    {
        Room(HeightOf(Look.Strong) + 6);
        pages[^1].Boxes.Add((Margin, y + 12));
        Add(Look.Strong, text, Margin + 20, Width - 20);
        y += 6;
    }

    /// <summary>Lines to write on, each with what goes there, kept on one page.</summary>
    public void AddBlanks(params string[] labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        Room(34 * labels.Length);
        foreach (var label in labels)
        {
            y += 20;
            Put(Look.Text, label, Margin);
            pages[^1].Lines.Add(new PaperLine(Margin + 170, y + 12, Width - 170));
            y += HeightOf(Look.Text);
        }
    }

    /// <summary>The pages, each with whose it is, its number and when it was made at the foot.</summary>
    public IReadOnlyList<PaperPage> Finish(string centreName, TimeZoneInfo zone, DateTimeOffset madeAtUtc)
    {
        var made = DisplayTime.Format(madeAtUtc, zone);
        return pages.Select((page, i) => new PaperPage(
            [
                .. page.Pieces,
                new PaperPiece(Words.Of("{0}, page {1} of {2}. Made {3}.", centreName, i + 1, pages.Count, made), Look.Small, Margin, PageHeight - Margin + 8),
            ],
            page.Lines, page.Boxes)).ToList();
    }

    /// <summary>The pages as a PDF.</summary>
    public static byte[] Draw(IReadOnlyList<PaperPage> pages, string title, string centreName, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(pages);
        using var output = new MemoryStream();
        using (var stream = new SKManagedWStream(output))
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = title,
            Author = centreName,
            Creator = "Alaga",
            Producer = "Alaga",
            Creation = madeAtUtc.UtcDateTime,
            Modified = madeAtUtc.UtcDateTime,
        }))
        using (var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true })
        using (var grey = new SKPaint { Color = new SKColor(0x59, 0x63, 0x6e), IsAntialias = true })
        using (var rule = new SKPaint { Color = new SKColor(0x59, 0x63, 0x6e), StrokeWidth = 0.75f, IsStroke = true, IsAntialias = true })
        {
            foreach (var page in pages)
            {
                var canvas = document.BeginPage(PageWidth, PageHeight);
                foreach (var line in page.Lines)
                {
                    canvas.DrawLine(line.X, line.Y, line.X + line.Length, line.Y, rule);
                }
                foreach (var (x, y) in page.Boxes)
                {
                    canvas.DrawRect(x, y - 11, 11, 11, rule);
                }
                foreach (var piece in page.Pieces)
                {
                    using var font = FontFor(piece.Look);
                    canvas.DrawText(piece.Text, piece.X, piece.Y, SKTextAlign.Left, font, piece.Look == Look.Small ? grey : ink);
                }
                document.EndPage();
            }
            document.Close();
        }
        return output.ToArray();
    }

    /// <summary>Starts a page when what comes next doesn't fit on this one.</summary>
    private void Room(float height)
    {
        if (y > Margin && y + height > Bottom)
        {
            NewPage();
        }
    }

    private void Put(Look look, string text, float x) => pages[^1].Pieces.Add(new PaperPiece(text, look, x, y + (HeightOf(look) * 0.75f)));

    private static List<string> Lines(Look look, string text, float width)
    {
        using var font = FontFor(look);
        return IncidentPdfMaker.Wrap(text, font, width).ToList();
    }

    private static SKFont FontFor(Look look) => look switch
    {
        Look.Title => IncidentPdfMaker.FontOf(bold: true, 17),
        Look.Heading => IncidentPdfMaker.FontOf(bold: true, 13),
        Look.Strong => IncidentPdfMaker.FontOf(bold: true, 10.5f),
        Look.Small => IncidentPdfMaker.FontOf(bold: false, 8.5f),
        Look.Large => IncidentPdfMaker.FontOf(bold: false, 13),
        _ => IncidentPdfMaker.FontOf(bold: false, 10.5f),
    };

    private static float HeightOf(Look look) => look switch
    {
        Look.Title => 23,
        Look.Heading or Look.Large => 19,
        Look.Small => 11.5f,
        _ => 14,
    };
}
