using Alaga.Ratios;
using Alaga.Web.Incidents;
using SkiaSharp;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.6, task 2: the signed incident report as a PDF, read back with PdfPig, and the email
/// that asks the family to read and sign it.
/// </summary>
public class IncidentPdfTests
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // 15:15 UTC is 10:15 AM in Toronto in December.
    private static IncidentPdfContent Content(string whatHappened = "Slipped on the wet slide and fell.") => new(
        Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), "Sunrise Main Street", "Maya Santos", new DateOnly(2024, 9, 14), Ontario,
        new DateTimeOffset(2026, 12, 7, 15, 15, 0, TimeSpan.Zero), "Playground, by the slide", whatHappened,
        "Scraped left palm", "Washed and covered with a bandage", "Sam, the room lead",
        "Grace Mensah", new DateTimeOffset(2026, 12, 7, 15, 20, 0, TimeSpan.Zero),
        "Dana Director", new DateTimeOffset(2026, 12, 7, 16, 0, 0, TimeSpan.Zero),
        "Ana Santos", "Mother", "ana@family.test", new DateTimeOffset(2026, 12, 7, 22, 30, 0, TimeSpan.Zero));

    /// <summary>Each page's words, one space between them.</summary>
    private static List<string> PagesOf(byte[] pdf, out string? title)
    {
        using var document = PdfDocument.Open(pdf);
        title = document.Information.Title;
        return document.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))).ToList();
    }

    private static string Words(string text) => string.Join(" ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public void ThePdf_SaysWhatTheReportSays_WhoSignedItAndWhen_InTheCentresTime()
    {
        var pdf = IncidentPdfMaker.Make(Content());

        Assert.Equal("%PDF-"u8.ToArray(), pdf[..5]);
        var pages = PagesOf(pdf, out var title);
        Assert.Equal("Incident report: Maya Santos", title);
        var page = Assert.Single(pages);
        foreach (var expected in new[]
        {
            "Incident report", "Sunrise Main Street", "Maya Santos, born September 14, 2024",
            "When it happened December 7, 2026 at 10:15 AM EST", "Where Playground, by the slide",
            "What happened Slipped on the wet slide and fell.", "Injury Scraped left palm",
            "First aid given Washed and covered with a bandage", "Who at the centre was told Sam, the room lead",
            "Logged by Grace Mensah, December 7, 2026 at 10:20 AM EST",
            "Last corrected by Dana Director, December 7, 2026 at 11:00 AM EST",
            "Signed by the family Ana Santos (Mother) read this report and signed it electronically in Alaga on December 7, 2026 at 5:30 PM EST, signed in as ana@family.test.",
            "Report aaaaaaaa-0000-4000-8000-000000000001.",
            "Maya Santos, incident report, page 1 of 1",
        })
        {
            Assert.Contains(Words(expected), page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AReportWithNoInjury_SaysNone_AndLeavesOutFirstAidAndTheCorrection()
    {
        var content = Content() with { Injury = null, FirstAid = null, WhoWasTold = null, CorrectedByName = null, CorrectedAtUtc = null, SignerAccount = null };

        var page = Assert.Single(PagesOf(IncidentPdfMaker.Make(content), out _));

        Assert.Contains("Injury None", page, StringComparison.Ordinal);
        Assert.Contains("Who at the centre was told Not recorded", page, StringComparison.Ordinal);
        Assert.DoesNotContain("First aid", page, StringComparison.Ordinal);
        Assert.DoesNotContain("corrected", page, StringComparison.Ordinal);
        Assert.Contains("signed it electronically in Alaga on December 7, 2026 at 5:30 PM EST.", page, StringComparison.Ordinal);
        Assert.DoesNotContain("signed in as", page, StringComparison.Ordinal);
    }

    [Fact]
    public void ALongReport_RunsOntoMorePages_EachNumbered_WithNoWordLost()
    {
        var words = Enumerable.Range(1, 900).Select(i => $"word{i}").ToList();
        var pdf = IncidentPdfMaker.Make(Content(string.Join(" ", words)));

        var pages = PagesOf(pdf, out _);
        Assert.True(pages.Count >= 2, $"{pages.Count} page(s)");
        for (var i = 0; i < pages.Count; i++)
        {
            Assert.Contains($"Maya Santos, incident report, page {i + 1} of {pages.Count}", pages[i], StringComparison.Ordinal);
        }
        var all = string.Join(" ", pages).Split(' ').ToHashSet();
        Assert.All(words, w => Assert.Contains(w, all));
        // The layout and the file agree on where each line falls.
        Assert.Equal(pages.Count, IncidentPdfMaker.Lines(Content(string.Join(" ", words))).Max(l => l.Page));
        Assert.All(IncidentPdfMaker.Lines(Content(string.Join(" ", words))), l => Assert.InRange(l.Y, 54, IncidentPdfMaker.PageHeight - 54 - 30));
    }

    [Fact]
    public void Wrap_BreaksBetweenWords_KeepsTheTextsOwnLineBreaks_AndSplitsOnlyAWordTooWideAlone()
    {
        using var font = new SKFont(SKTypeface.Default, 11);
        const float width = 120;

        var lines = IncidentPdfMaker.Wrap("She tripped over a toy truck near the reading corner\nand cried briefly.", font, width).ToList();
        Assert.True(lines.Count >= 3, string.Join("|", lines));
        Assert.All(lines, l => Assert.True(font.MeasureText(l) <= width, $"'{l}' is too wide"));
        Assert.Equal("She tripped over a toy truck near the reading corner and cried briefly.", string.Join(" ", lines));
        Assert.StartsWith("and", lines[lines.FindIndex(l => l.EndsWith("corner", StringComparison.Ordinal)) + 1], StringComparison.Ordinal);

        var long1 = new string('x', 80);
        var split = IncidentPdfMaker.Wrap(long1, font, width).ToList();
        Assert.True(split.Count >= 2);
        Assert.Equal(long1, string.Concat(split));
        Assert.All(split, l => Assert.True(font.MeasureText(l) <= width));

        Assert.Equal([""], IncidentPdfMaker.Wrap("", font, width));
    }

    [Fact]
    public void TheEmail_SaysWhatHappenedAndWhen_InTheCentresTime_AndAsksToSign()
    {
        var childId = Guid.NewGuid();
        var incident = new IncidentRecord(Guid.NewGuid(), childId, new DateTimeOffset(2026, 12, 7, 15, 15, 0, TimeSpan.Zero),
            "Playground", "Fell off the slide.", Injury: "Scraped knee", FirstAid: "Cold pack");
        var link = "https://alaga.test" + IncidentService.FamilyIncidentPath(childId, incident.Id);

        var email = IncidentService.Email("ana@family.test", "Maya", "Sunrise Main Street", incident, Ontario, link);

        Assert.Equal("ana@family.test", email.To);
        Assert.Equal("Incident report for Maya: please read and sign", email.Subject);
        Assert.Equal(
            """
            Sunrise Main Street logged an incident involving Maya at 10:15 AM on Monday, December 7.

            Where: Playground
            What happened: Fell off the slide.
            Injury: Scraped knee
            First aid given: Cold pack

            Please read the report and sign it in Alaga:
            """.ReplaceLineEndings("\n"),
            email.Body);
        Assert.Equal($"https://alaga.test/app/family/{childId}/incidents/{incident.Id}", email.Link);

        var noLink = IncidentService.Email("ana@family.test", "Maya", "Sunrise Main Street", incident with { Injury = null, FirstAid = null }, Ontario, null);
        Assert.Contains("Injury: None\n", noLink.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("First aid", noLink.Body, StringComparison.Ordinal);
        Assert.EndsWith("Please read the report and sign it: open Alaga and choose Incident reports on Maya's page.", noLink.Body, StringComparison.Ordinal);
        Assert.Null(noLink.Link);
    }

    [Fact]
    public void ThePaths_AreTheFamilyPageAndThePdfs()
    {
        var (child, incident) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal($"/app/family/{child}/incidents/{incident}", IncidentService.FamilyIncidentPath(child, incident));
        Assert.Equal($"/app/family/{child}/incidents/{incident}/pdf", IncidentService.FamilyPdfPath(child, incident));
        Assert.Equal($"/app/incidents/{incident}/pdf", IncidentService.OfficePdfPath(incident));
    }
}
