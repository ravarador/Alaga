using Alaga.Ratios;
using Alaga.Ratios.Localization;
using Alaga.Web.Incidents;
using SkiaSharp;

namespace Alaga.Web.Safety;

/// <summary>
/// Draws the emergency sheets as a PDF (Alberta plan, task 8): US Letter on its side, one room after
/// another, each starting a new page with its own page numbers, so a room's pages can be taken on
/// their own. Every page has the emergency numbers and the column headings again, and a child's row
/// stays on one page. The words are laid out first (<see cref="Pages"/>), so a test can read them.
/// </summary>
public static class EmergencySheetMaker
{
    public const float PageWidth = 792;

    public const float PageHeight = 612;

    private const float Margin = 36;
    private const float FooterHeight = 28;
    private const float CellPadding = 5;

    /// <summary>The columns' widths: the child, the parents, the emergency contacts, and health.</summary>
    private static readonly float[] Columns = [158, 168, 168, 226];

    /// <summary>How a piece of text looks.</summary>
    public enum Look
    {
        Title,
        Centre,
        Number,
        Heading,
        Name,
        Text,
        Phone,

        /// <summary>Who must never be given the child, and a severe allergy: dark red, and bold to stand out in black and white too.</summary>
        Warning,
        Small,
    }

    /// <summary>One line of text, where it goes on its page.</summary>
    /// <param name="Column">The column it is in, from 0, or null outside the table.</param>
    public sealed record Piece(string Text, Look Look, float X, float Y, int? Column = null);

    /// <summary>A page: its room, its number among the room's pages, its text, and where the lines between children go.</summary>
    public sealed record Page(string RoomName, int Number, int Of, IReadOnlyList<Piece> Pieces, IReadOnlyList<float> Rules);

    /// <summary>The sheets laid out: every room's pages, one room after another.</summary>
    public static IReadOnlyList<Page> Pages(CentreEmergencyRecords records, DateTimeOffset madeAtUtc)
    {
        ArgumentNullException.ThrowIfNull(records);
        var made = Alaga.Shared.DisplayTime.Format(madeAtUtc, CentreTime.Zone(records.TimeZoneId));
        return records.Rooms.SelectMany(r => PagesOf(r, records, made)).ToList();
    }

    /// <summary>The PDF file.</summary>
    public static byte[] Make(CentreEmergencyRecords records, DateTimeOffset madeAtUtc)
    {
        var pages = Pages(records, madeAtUtc);
        using var output = new MemoryStream();
        using (var stream = new SKManagedWStream(output))
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = Words.Of("Emergency records: {0}", records.Rooms.Count == 1 ? records.Rooms[0].Name : records.CentreName),
            Author = records.CentreName,
            Creator = "Alaga",
            Producer = "Alaga",
            Creation = madeAtUtc.UtcDateTime,
            Modified = madeAtUtc.UtcDateTime,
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
                    canvas.DrawLine(Margin, y, PageWidth - Margin, y, rule);
                }
                foreach (var piece in page.Pieces)
                {
                    using var font = FontFor(piece.Look);
                    canvas.DrawText(piece.Text, piece.X, piece.Y, SKTextAlign.Left, font, piece.Look switch
                    {
                        Look.Heading or Look.Small or Look.Centre => grey,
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

    private static IEnumerable<Page> PagesOf(EmergencyRoom room, CentreEmergencyRecords records, string made)
    {
        var pages = new List<(List<Piece> Pieces, List<float> Rules)>();
        const float bottom = PageHeight - Margin - FooterHeight;
        var y = 0f;
        var top = 0f;
        void NewPage()
        {
            var (pieces, rules, start) = Head(room, records);
            pages.Add((pieces, rules));
            y = top = start;
        }
        NewPage();
        foreach (var child in room.Children)
        {
            var cells = Cells(child).Select((parts, column) => Wrapped(parts, Columns[column] - CellPadding).ToList()).ToList();
            var next = new int[cells.Count];
            var height = cells.Max(lines => lines.Sum(l => HeightOf(l.Look))) + (2 * CellPadding);
            if (y > top && y + height > bottom)
            {
                NewPage();
            }
            // One pass, unless the child's record is longer than a whole page: then it goes on over the page.
            while (true)
            {
                var (pieces, rules) = pages[^1];
                var end = y;
                for (var column = 0; column < cells.Count; column++)
                {
                    var x = Margin + Columns.Take(column).Sum();
                    var at = y + CellPadding;
                    while (next[column] < cells[column].Count && at + HeightOf(cells[column][next[column]].Look) <= bottom)
                    {
                        var (look, text) = cells[column][next[column]++];
                        at += HeightOf(look);
                        pieces.Add(new Piece(text, look, x, at - (HeightOf(look) * 0.25f), column));
                    }
                    end = Math.Max(end, at + CellPadding);
                }
                y = end;
                rules.Add(y);
                if (cells.Select((lines, column) => next[column] < lines.Count).All(more => !more))
                {
                    break;
                }
                NewPage();
            }
        }
        for (var i = 0; i < pages.Count; i++)
        {
            var (pieces, rules) = pages[i];
            var foot = PageHeight - Margin - FooterHeight + 14;
            pieces.Add(new Piece(Words.Of("{0}, {1}, page {2} of {3}. Made {4}.", records.CentreName, room.Name, i + 1, pages.Count, made), Look.Small, Margin, foot));
            pieces.Add(new Piece(Words.Of("Private: keep this with staff, and shred it when you print a new one."), Look.Small, Margin, foot + HeightOf(Look.Small)));
            yield return new Page(room.Name, i + 1, pages.Count, pieces, rules);
        }
    }

    /// <summary>The top of every page: whose sheet it is, the emergency numbers, and the columns' headings.</summary>
    private static (List<Piece> Pieces, List<float> Rules, float Start) Head(EmergencyRoom room, CentreEmergencyRecords records)
    {
        var pieces = new List<Piece>();
        var y = Margin;
        void Add(Look look, string text)
        {
            foreach (var (_, line) in Wrapped([(look, text)], PageWidth - (2 * Margin)))
            {
                y += HeightOf(look);
                pieces.Add(new Piece(line, look, Margin, y - (HeightOf(look) * 0.25f)));
            }
        }
        Add(Look.Title, Words.Of("Emergency records: {0}", room.Name));
        Add(Look.Centre, records.CentreName);
        y += 4;
        // The numbers side by side, and on another line if they don't fit.
        var x = Margin;
        y += HeightOf(Look.Number);
        using (var font = FontFor(Look.Number))
        {
            foreach (var number in EmergencyRecordRules.Numbers(records.Province).Select(EmergencyRecordWords.Describe))
            {
                var width = font.MeasureText(number);
                if (x > Margin && x + width > PageWidth - Margin)
                {
                    x = Margin;
                    y += HeightOf(Look.Number);
                }
                pieces.Add(new Piece(number, Look.Number, x, y - (HeightOf(Look.Number) * 0.25f)));
                x += width + 28;
            }
        }
        y += 6;
        string[] headings = [Words.Of("Child"), Words.Of("Parents"), Words.Of("Emergency contacts"), Words.Of("Allergies and health")];
        for (var column = 0; column < headings.Length; column++)
        {
            pieces.Add(new Piece(headings[column], Look.Heading, Margin + Columns.Take(column).Sum(), y + (HeightOf(Look.Heading) * 0.75f), column));
        }
        y += HeightOf(Look.Heading) + 2;
        return (pieces, [y], y);
    }

    /// <summary>A child's row: the child, the parents, the emergency contacts, and health.</summary>
    private static IReadOnlyList<(Look Look, string Text)>[] Cells(EmergencyRecord child)
    {
        var who = new List<(Look, string)> { (Look.Name, child.ChildName) };
        if (child.GoesBy is { } name)
        {
            who.Add((Look.Text, EmergencyRecordWords.GoesBy(name)));
        }
        who.Add((Look.Text, EmergencyRecordWords.Born(child.DateOfBirth)));
        if (child.StartsOn is { } day)
        {
            who.Add((Look.Text, EmergencyRecordWords.Starts(day)));
        }
        who.AddRange(child.NeverReleaseTo.Select(p => (Look.Warning, EmergencyRecordWords.NeverRelease(p))));

        var health = new List<(Look, string)>();
        foreach (var note in child.Health)
        {
            health.Add((note.IsSevere ? Look.Warning : Look.Text, EmergencyRecordWords.Describe(note)));
            if (note.Instructions is { } todo)
            {
                health.Add((Look.Text, todo));
            }
        }
        if (health.Count == 0)
        {
            health.Add((Look.Text, EmergencyRecordWords.NoHealthOnFile));
        }
        if (child.Immunization is { } immunization)
        {
            health.Add((Look.Text, EmergencyRecordWords.Immunization(immunization)));
        }
        return [who, People(child.Parents), People(child.Contacts), health];
    }

    private static List<(Look, string)> People(IReadOnlyList<EmergencyPerson> people) => people.Count == 0
        ? [(Look.Text, EmergencyRecordWords.NobodyOnFile)]
        : people.SelectMany(p => new[]
        {
            (p.MayNotPickUp ? Look.Warning : Look.Text, EmergencyRecordWords.Describe(p)),
            (p.Phone is null ? Look.Text : Look.Phone, EmergencyRecordWords.Phone(p)),
        }).ToList();

    private static IEnumerable<(Look Look, string Text)> Wrapped(IEnumerable<(Look Look, string Text)> parts, float width)
    {
        foreach (var (look, text) in parts)
        {
            using var font = FontFor(look);
            foreach (var line in IncidentPdfMaker.Wrap(text, font, width))
            {
                yield return (look, line);
            }
        }
    }

    /// <summary>The font for a piece of text, with exact widths as in the other PDFs.</summary>
    public static SKFont FontFor(Look look) => look switch
    {
        Look.Title => IncidentPdfMaker.FontOf(bold: true, 18),
        Look.Centre => IncidentPdfMaker.FontOf(bold: false, 11),
        Look.Number => IncidentPdfMaker.FontOf(bold: true, 12.5f),
        Look.Heading => IncidentPdfMaker.FontOf(bold: true, 9.5f),
        Look.Name => IncidentPdfMaker.FontOf(bold: true, 11),
        Look.Phone => IncidentPdfMaker.FontOf(bold: true, 10.5f),
        Look.Warning => IncidentPdfMaker.FontOf(bold: true, 10),
        Look.Small => IncidentPdfMaker.FontOf(bold: false, 8.5f),
        _ => IncidentPdfMaker.FontOf(bold: false, 10),
    };

    private static float HeightOf(Look look) => look switch
    {
        Look.Title => 22,
        Look.Centre => 14,
        Look.Number => 17,
        Look.Name or Look.Phone => 13.5f,
        Look.Small => 11,
        _ => 12.5f,
    };
}
