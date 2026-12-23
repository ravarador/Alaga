using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Shared;
using Alaga.Web.Incidents;
using SkiaSharp;

namespace Alaga.Web.Outings;

/// <summary>
/// An outing on paper (gaps in the plan, task 5): the list of every child's answer, for an inspector and
/// for the centre's own file, and a form to sign for each family still to answer, a page each. US Letter.
/// The words are laid out first (<see cref="ListPages"/>, <see cref="FormPages"/>), so a test can read them.
/// </summary>
/// <remarks>
/// The form has what Alberta's licensing handbook asks of a consent to an off-site activity: the child's
/// name, what they do and how long it takes, the transportation, the supervision, how to reach the program,
/// and the parent's name, signature and date (Child care licensing handbook, facility-based programs).
/// </remarks>
public static class OutingPdfMaker
{
    public const float PageWidth = 612;

    public const float PageHeight = 792;

    private const float Margin = 54;
    private const float Width = PageWidth - (2 * Margin);
    private const float Bottom = PageHeight - Margin - 24;

    /// <summary>The list's columns: the child, the answer, and who signed.</summary>
    private static readonly float[] Columns = [150, 124, 230];

    /// <summary>How a piece of text looks.</summary>
    public enum Look
    {
        Title,
        Heading,
        Strong,
        Text,
        Small,
    }

    /// <summary>One line of text, where it goes on its page.</summary>
    public sealed record Piece(string Text, Look Look, float X, float Y);

    /// <summary>A line to write on, or between rows.</summary>
    public sealed record Line(float X, float Y, float Length);

    /// <summary>A page: its text, its lines, and the boxes to tick, each by its left and bottom.</summary>
    public sealed record Page(IReadOnlyList<Piece> Pieces, IReadOnlyList<Line> Lines, IReadOnlyList<(float X, float Y)> Boxes);

    /// <summary>The list of consents: what the families were told, and each child's answer.</summary>
    public static byte[] List(OutingView outing, DateTimeOffset madeAtUtc) =>
        Draw(ListPages(outing, madeAtUtc), Words.Of("Outing: {0}", OutingWords.Title(outing.Plan)), outing.CentreName, madeAtUtc);

    /// <summary>A form for each family the centre still waits for.</summary>
    public static byte[] Forms(OutingView outing, DateTimeOffset madeAtUtc) =>
        Draw(FormPages(outing, madeAtUtc), Words.Of("Consent for an outing: {0}", OutingWords.Title(outing.Plan)), outing.CentreName, madeAtUtc);

    public static IReadOnlyList<Page> ListPages(OutingView outing, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(outing);
        var paper = new Paper();
        paper.Add(Look.Title, Words.Of("Outing: {0}", OutingWords.Title(outing.Plan)));
        paper.Add(Look.Text, Where(outing));
        if (OutingText.Ended(outing) is { } ended)
        {
            paper.Add(Look.Strong, ended);
        }
        paper.Space(8);
        paper.Add(Look.Heading, Words.Of("What the families were told"));
        paper.AddParts(outing.Plan);
        paper.Add(Look.Small, Words.Of("Planned by {0} on {1}.", outing.PlannedBy, Dates.Format(outing.PlannedAt, "MMMM d, yyyy 'at' h:mm tt")));
        paper.Space(8);
        paper.Add(Look.Heading, Words.Of("The children"));
        paper.Add(Look.Text, outing.CountsText);
        if (!outing.IsOpen)
        {
            paper.Add(Look.Small, Words.Of("Only children whose family answered are listed. The others stayed at the centre."));
        }
        paper.Space(4);
        var day = !outing.IsOpen && outing.EndedAt is { } at ? DateOnly.FromDateTime(at.DateTime) : outing.Today;
        foreach (var child in outing.Children)
        {
            var rows = new List<(Look, string)[]>
            {
                new[]
                {
                    (Look.Strong, child.Name),
                    (Look.Text, OutingWords.Standing(outing.Plan.Kind, child.Answer, day)),
                    (Look.Text, child.Answer is { } answer ? OutingWords.Signed(answer) : ""),
                },
            };
            // An answer that was changed is part of the record.
            rows.AddRange(child.Answers.Skip(1).Select(before => new[]
            {
                (Look.Small, ""),
                (Look.Small, before.MayGo ? Words.Of("Before that: may go") : Words.Of("Before that: stays at the centre")),
                (Look.Small, OutingWords.Signed(before)),
            }));
            paper.AddRow(rows);
        }
        return paper.Finish(outing, madeAtUtc);
    }

    public static IReadOnlyList<Page> FormPages(OutingView outing, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(outing);
        var paper = new Paper();
        foreach (var (child, isFirst) in outing.Children.Where(c => c.IsAwaited).Select((c, i) => (c, i == 0)))
        {
            if (!isFirst)
            {
                paper.NewPage();
            }
            paper.Add(Look.Title, Words.Of("Consent for an outing"));
            paper.Add(Look.Text, Where(outing));
            paper.Space(8);
            paper.Add(Look.Strong, Words.Of("Child: {0}", child.Name));
            paper.Space(4);
            paper.AddParts(outing.Plan);
            paper.Space(10);
            paper.Add(Look.Text, Words.Of("I have read what is planned."));
            paper.Space(4);
            paper.AddChoice(Words.Of("Yes, {0} may go.", child.Name));
            paper.AddChoice(Words.Of("No, {0} stays at the centre.", child.Name));
            if (outing.Plan.Kind == OutingKind.Regular)
            {
                paper.Space(4);
                paper.Add(Look.Text, Words.Of("A yes is good for a year from the day I sign. I can take it back at any time."));
            }
            paper.Space(14);
            foreach (var label in new[] { Words.Of("Name of the parent or guardian"), Words.Of("Signature"), Words.Of("Date") })
            {
                paper.AddBlank(label);
            }
            paper.Space(8);
            paper.Add(Look.Small, Words.Of("Please give this back to the centre before the children leave. A child whose family hasn't said yes stays at the centre."));
        }
        return paper.Finish(outing, madeAtUtc);
    }

    private static string Where(OutingView outing) => Words.Of("{0}: {1}", outing.CentreName, string.Join(", ", outing.Rooms.Select(r => r.Name)));

    /// <summary>Lays out one line under another, and starts a page when one is full.</summary>
    private sealed class Paper
    {
        private readonly List<(List<Piece> Pieces, List<Line> Lines, List<(float X, float Y)> Boxes)> pages = [([], [], [])];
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

        /// <summary>What the families are told, each heading with its text beside it.</summary>
        public void AddParts(OutingPlan plan)
        {
            const float headings = 130;
            foreach (var (heading, text) in OutingWords.Parts(plan))
            {
                var left = Lines(Look.Strong, heading, headings - 8).ToList();
                var right = Lines(Look.Text, text, Width - headings).ToList();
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

        /// <summary>One child in the list, kept on one page.</summary>
        public void AddRow(IReadOnlyList<(Look Look, string Text)[]> rows)
        {
            var laid = rows.Select(cells => cells.Select((c, column) => (c.Look, Lines: Lines(c.Look, c.Text, Columns[column] - 8).ToList())).ToList()).ToList();
            static float Height(List<(Look Look, List<string> Lines)> cells) => cells.Max(c => c.Lines.Count * HeightOf(c.Look));
            Room(laid.Sum(Height) + 8);
            pages[^1].Lines.Add(new Line(Margin, y, Width));
            y += 4;
            foreach (var cells in laid)
            {
                var top = y;
                for (var column = 0; column < cells.Count; column++)
                {
                    y = top;
                    foreach (var line in cells[column].Lines)
                    {
                        Put(cells[column].Look, line, Margin + Columns.Take(column).Sum());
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

        /// <summary>A line to write on, with what goes there.</summary>
        public void AddBlank(string label)
        {
            Room(34);
            y += 20;
            Put(Look.Text, label, Margin);
            pages[^1].Lines.Add(new Line(Margin + 170, y + 12, Width - 170));
            y += HeightOf(Look.Text);
        }

        public IReadOnlyList<Page> Finish(OutingView outing, DateTimeOffset madeAtUtc)
        {
            var made = DisplayTime.Format(madeAtUtc, outing.TimeZone);
            return pages.Select((page, i) => new Page(
                [
                    .. page.Pieces,
                    new Piece(Words.Of("{0}, page {1} of {2}. Made {3}.", outing.CentreName, i + 1, pages.Count, made), Look.Small, Margin, PageHeight - Margin + 8),
                ],
                page.Lines, page.Boxes)).ToList();
        }

        /// <summary>Starts a page when what comes next doesn't fit on this one.</summary>
        private void Room(float height)
        {
            if (y > Margin && y + height > Bottom)
            {
                NewPage();
            }
        }

        private void Put(Look look, string text, float x) => pages[^1].Pieces.Add(new Piece(text, look, x, y + (HeightOf(look) * 0.75f)));

        private static IEnumerable<string> Lines(Look look, string text, float width)
        {
            using var font = FontFor(look);
            return IncidentPdfMaker.Wrap(text, font, width).ToList();
        }
    }

    private static byte[] Draw(IReadOnlyList<Page> pages, string title, string centreName, DateTimeOffset madeAtUtc)
    {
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

    private static SKFont FontFor(Look look) => look switch
    {
        Look.Title => IncidentPdfMaker.FontOf(bold: true, 17),
        Look.Heading => IncidentPdfMaker.FontOf(bold: true, 13),
        Look.Strong => IncidentPdfMaker.FontOf(bold: true, 10.5f),
        Look.Small => IncidentPdfMaker.FontOf(bold: false, 8.5f),
        _ => IncidentPdfMaker.FontOf(bold: false, 10.5f),
    };

    private static float HeightOf(Look look) => look switch
    {
        Look.Title => 23,
        Look.Heading => 19,
        Look.Small => 11.5f,
        _ => 14,
    };
}
