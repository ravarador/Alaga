using Alaga.Ratios.Localization;
using SkiaSharp;

namespace Alaga.Web.Incidents;

/// <summary>What the signed incident report PDF says (Milestone 1.6, task 2). Times are shown in <paramref name="Zone"/>, the centre's.</summary>
public sealed record IncidentPdfContent(
    Guid IncidentId, string CentreName, string ChildName, DateOnly DateOfBirth, TimeZoneInfo Zone,
    DateTimeOffset OccurredAtUtc, string Location, string WhatHappened, string? Injury, string? FirstAid, string? WhoWasTold,
    string RecordedByName, DateTimeOffset RecordedAtUtc, string? CorrectedByName, DateTimeOffset? CorrectedAtUtc,
    string SignedByName, string SignerRelationship, string? SignerAccount, DateTimeOffset SignedAtUtc);

/// <summary>
/// Makes the signed incident report as a PDF (Milestone 1.6, task 2; audit M7), with Skia's PDF
/// backend, which the app already ships for photos, and the Inter font inside the app. The words
/// are laid out first (<see cref="Lines"/>), so a test can read them, then drawn on US Letter
/// pages with a page number on each.
/// </summary>
public static class IncidentPdfMaker
{
    public const float PageWidth = 612;

    public const float PageHeight = 792;

    private const float Margin = 54;
    private const float ContentWidth = PageWidth - (2 * Margin);
    private const float FooterHeight = 30;

    private static readonly Lazy<SKTypeface> Regular = new(() => Load("Alaga.Fonts.Inter-Regular.otf"));
    private static readonly Lazy<SKTypeface> Bold = new(() => Load("Alaga.Fonts.Inter-Bold.otf"));

    /// <summary>The kinds of line on the page, each with its own font size and spacing.</summary>
    public enum Style
    {
        Title,
        Subtitle,
        Heading,
        Label,
        Text,
        Small,
    }

    /// <summary>One line as laid out: its words, how it looks, and the page it falls on (from 1).</summary>
    public sealed record Line(string Text, Style Style, int Page, float Y);

    /// <summary>The report's parts in order: a heading or label, and its text.</summary>
    public static IReadOnlyList<(Style Style, string Text)> Parts(IncidentPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        string At(DateTimeOffset utc) => Alaga.Shared.DisplayTime.Format(utc, content.Zone);
        var parts = new List<(Style, string)>
        {
            (Style.Title, Words.Of("Incident report")),
            (Style.Subtitle, content.CentreName),
            (Style.Label, Words.Of("Child")),
            (Style.Text, Words.Of("{0}, born {1}", content.ChildName, Dates.Format(content.DateOfBirth, "MMMM d, yyyy"))),
            (Style.Label, Words.Of("When it happened")),
            (Style.Text, At(content.OccurredAtUtc)),
            (Style.Label, Words.Of("Where")),
            (Style.Text, content.Location),
            (Style.Label, Words.Of("What happened")),
            (Style.Text, content.WhatHappened),
            (Style.Label, Words.Of("Injury")),
            (Style.Text, content.Injury ?? Words.Of("None")),
        };
        if (content.FirstAid is not null)
        {
            parts.Add((Style.Label, Words.Of("First aid given")));
            parts.Add((Style.Text, content.FirstAid));
        }
        parts.Add((Style.Label, Words.Of("Who at the centre was told")));
        parts.Add((Style.Text, content.WhoWasTold ?? Words.Of("Not recorded")));
        parts.Add((Style.Label, Words.Of("Logged by")));
        parts.Add((Style.Text, $"{content.RecordedByName}, {At(content.RecordedAtUtc)}"));
        if (content.CorrectedByName is not null && content.CorrectedAtUtc is { } corrected)
        {
            parts.Add((Style.Label, Words.Of("Last corrected by")));
            parts.Add((Style.Text, $"{content.CorrectedByName}, {At(corrected)}"));
        }
        parts.Add((Style.Heading, Words.Of("Signed by the family")));
        parts.Add((Style.Text, content.SignerAccount is null
            ? Words.Of("{0} ({1}) read this report and signed it electronically in Alaga on {2}.", content.SignedByName, content.SignerRelationship, At(content.SignedAtUtc))
            : Words.Of("{0} ({1}) read this report and signed it electronically in Alaga on {2}, signed in as {3}.",
                content.SignedByName, content.SignerRelationship, At(content.SignedAtUtc), content.SignerAccount)));
        parts.Add((Style.Small, Words.Of("Report {0}. Made by Alaga when the report was signed; it is kept in {1}'s file and isn't changed afterwards.", content.IncidentId, content.ChildName)));
        return parts;
    }

    /// <summary>The report's lines, wrapped to the page's width and split into pages.</summary>
    public static IReadOnlyList<Line> Lines(IncidentPdfContent content) => Lines(Parts(content));

    /// <summary>
    /// Any document's lines, wrapped to the page's width and split into pages. The enrollment
    /// forms (Milestone 2.5, task 4) are laid out the same way.
    /// </summary>
    public static IReadOnlyList<Line> Lines(IEnumerable<(Style Style, string Text)> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var lines = new List<Line>();
        var page = 1;
        var y = Margin;
        foreach (var (style, text) in parts)
        {
            using var font = FontFor(style);
            var (before, height) = Spacing(style);
            y += before;
            foreach (var wrapped in Wrap(text, font, ContentWidth))
            {
                if (y + height > PageHeight - Margin - FooterHeight)
                {
                    page++;
                    y = Margin;
                }
                y += height;
                lines.Add(new Line(wrapped, style, page, y));
            }
        }
        return lines;
    }

    /// <summary>The PDF file.</summary>
    public static byte[] Make(IncidentPdfContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Make(Parts(content), Words.Of("Incident report: {0}", content.ChildName), content.CentreName, content.SignedAtUtc,
            Words.Of("{0}, incident report", content.ChildName));
    }

    /// <summary>
    /// Any document as a PDF: its parts laid out on US Letter pages, with
    /// "<paramref name="footer"/>, page n of m" at the foot of each.
    /// </summary>
    public static byte[] Make(IEnumerable<(Style Style, string Text)> parts, string title, string author, DateTimeOffset madeAtUtc, string footer)
    {
        var lines = Lines(parts);
        var pages = lines.Count == 0 ? 1 : lines[^1].Page;
        using var output = new MemoryStream();
        using (var stream = new SKManagedWStream(output))
        using (var document = SKDocument.CreatePdf(stream, new SKDocumentPdfMetadata
        {
            Title = title,
            Author = author,
            Creator = "Alaga",
            Producer = "Alaga",
            Creation = madeAtUtc.UtcDateTime,
            Modified = madeAtUtc.UtcDateTime,
        }))
        using (var ink = new SKPaint { Color = SKColors.Black, IsAntialias = true })
        using (var grey = new SKPaint { Color = new SKColor(0x59, 0x63, 0x6e), IsAntialias = true })
        {
            for (var number = 1; number <= pages; number++)
            {
                var canvas = document.BeginPage(PageWidth, PageHeight);
                foreach (var line in lines.Where(l => l.Page == number))
                {
                    using var font = FontFor(line.Style);
                    canvas.DrawText(line.Text, Margin, line.Y, SKTextAlign.Left, font, line.Style is Style.Label or Style.Small or Style.Subtitle ? grey : ink);
                }
                using (var small = FontFor(Style.Small))
                {
                    canvas.DrawText(Words.Of("{0}, page {1} of {2}", footer, number, pages), Margin, PageHeight - Margin + 12, SKTextAlign.Left, small, grey);
                }
                document.EndPage();
            }
            document.Close();
        }
        return output.ToArray();
    }

    /// <summary>
    /// Splits text into lines no wider than <paramref name="width"/>: at the text's own line
    /// breaks, then between words, and inside a word only when the word alone is too wide.
    /// </summary>
    public static IEnumerable<string> Wrap(string text, SKFont font, float width)
    {
        ArgumentNullException.ThrowIfNull(font);
        foreach (var paragraph in (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = line.Length == 0 ? word : $"{line} {word}";
                if (font.MeasureText(candidate) <= width)
                {
                    line = candidate;
                    continue;
                }
                if (line.Length > 0)
                {
                    yield return line;
                }
                line = word;
                while (font.MeasureText(line) > width)
                {
                    var fits = 1;
                    while (fits < line.Length && font.MeasureText(line[..(fits + 1)]) <= width)
                    {
                        fits++;
                    }
                    yield return line[..fits];
                    line = line[fits..];
                }
            }
            yield return line;
        }
    }

    /// <summary>
    /// The font for a kind of line. Glyphs are placed at their exact widths, not rounded to whole
    /// points: rounded, the spaces in the small bold labels came out too narrow to see.
    /// </summary>
    private static SKFont FontFor(Style style)
    {
        var (bold, size) = style switch
        {
            Style.Title => (true, 20f),
            Style.Subtitle => (false, 12f),
            Style.Heading => (true, 13f),
            Style.Label => (true, 9.5f),
            Style.Small => (false, 8.5f),
            _ => (false, 11f),
        };
        return FontOf(bold, size);
    }

    /// <summary>The app's PDF font in a size, for the PDFs with a layout of their own too.</summary>
    internal static SKFont FontOf(bool bold, float size) => new((bold ? Bold : Regular).Value, size)
    {
        Subpixel = true,
        LinearMetrics = true,
        Hinting = SKFontHinting.None,
    };

    /// <summary>The space above a part's first line, and each line's height.</summary>
    private static (float Before, float Height) Spacing(Style style) => style switch
    {
        Style.Title => (0, 24),
        Style.Subtitle => (2, 16),
        Style.Heading => (20, 17),
        Style.Label => (12, 13),
        Style.Small => (18, 11),
        _ => (1, 15),
    };

    private static SKTypeface Load(string resource)
    {
        using var stream = typeof(IncidentPdfMaker).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"The font {resource} isn't in the app.");
        using var data = SKData.Create(stream);
        return SKTypeface.FromData(data) ?? throw new InvalidOperationException($"The font {resource} couldn't be read.");
    }
}
