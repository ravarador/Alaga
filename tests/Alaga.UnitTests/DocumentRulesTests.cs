using System.Text;
using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Documents;

namespace Alaga.UnitTests;

/// <summary>Milestone 2.6, task 2: what a centre may publish as its parent handbook or program statement, and how the log words it.</summary>
public sealed class DocumentRulesTests
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF\n");

    [Fact]
    public void APdfWithATitle_IsFine() =>
        Assert.Empty(DocumentService.Check("Parent handbook", null, "handbook.pdf", Pdf));

    [Fact]
    public void EachProblem_IsNamed_InTheFormsOrder() =>
        Assert.Equal(
            [
                "Give the document a title.",
                $"What changed can be at most {CentreDocument.MaxNoteLength} characters.",
                "Choose the PDF to publish.",
            ],
            DocumentService.Check("", new string('a', CentreDocument.MaxNoteLength + 1), null, null));

    [Fact]
    public void ATitleTooLong_IsRefused() =>
        Assert.Equal([$"The title can be at most {CentreDocument.MaxTitleLength} characters."],
            DocumentService.Check(new string('a', CentreDocument.MaxTitleLength + 1), null, "h.pdf", Pdf));

    [Fact]
    public void AFileThatIsntAPdf_IsRefused_ByItsName()
    {
        var word = Encoding.ASCII.GetBytes("PK\u0003\u0004 word document");
        Assert.Equal(["handbook.docx isn't a PDF. Save the document as PDF and choose it again."], DocumentService.Check("Handbook", null, "handbook.docx", word));
        Assert.Equal(["The file isn't a PDF. Save the document as PDF and choose it again."], DocumentService.Check("Handbook", null, null, word));
        // A file named .pdf is judged by its content, not its name.
        Assert.Equal(["fake.pdf isn't a PDF. Save the document as PDF and choose it again."], DocumentService.Check("Handbook", null, "fake.pdf", word));
    }

    [Fact]
    public void APdfOverTenMegabytes_IsRefused()
    {
        var large = new byte[CentreDocument.MaxBytes + 1];
        Pdf.CopyTo(large, 0);
        Assert.Equal(["The PDF is larger than 10 MB. Save it smaller (for example, with smaller pictures)."], DocumentService.Check("Handbook", null, "h.pdf", large));
        var largest = new byte[CentreDocument.MaxBytes];
        Pdf.CopyTo(largest, 0);
        Assert.Empty(DocumentService.Check("Handbook", null, "h.pdf", largest));
    }

    [Theory]
    [InlineData("%PDF-1.4", true)]
    [InlineData("%PDF-", true)]
    [InlineData("%PDF", false)]
    [InlineData(" %PDF-1.4", false)]
    [InlineData("%pdf-1.4", false)]
    [InlineData("", false)]
    public void APdf_StartsWithItsHeader(string start, bool isPdf) =>
        Assert.Equal(isPdf, DocumentService.IsPdf(Encoding.ASCII.GetBytes(start)));

    [Theory]
    [InlineData("handbook.pdf", "Parent handbook", "handbook.pdf")]
    [InlineData("Handbook.PDF", "Parent handbook", "Handbook.PDF")]
    [InlineData("C:\\Users\\dana\\handbook.pdf", "Parent handbook", "handbook.pdf")]
    [InlineData("/home/dana/handbook.pdf", "Parent handbook", "handbook.pdf")]
    [InlineData("handbook", "Parent handbook", "handbook.pdf")]
    [InlineData(null, "Parent handbook", "Parent handbook.pdf")]
    [InlineData("  ", " Program statement ", "Program statement.pdf")]
    public void TheDownload_KeepsTheFilesNameWithoutFolders(string? given, string title, string expected) =>
        Assert.Equal(expected, DocumentService.FileNameFor(given, title));

    [Fact]
    public void AVeryLongFileName_IsShortenedKeepingItsEnding()
    {
        var name = DocumentService.FileNameFor(new string('a', 300) + ".pdf", "Handbook");
        Assert.Equal(CentreDocument.MaxFileNameLength, name.Length);
        Assert.EndsWith(".pdf", name);
    }

    [Fact]
    public void EachKind_HasItsName()
    {
        Assert.Equal("Parent handbook", DocumentService.Describe(DocumentKind.ParentHandbook));
        Assert.Equal("Program statement", DocumentService.Describe(DocumentKind.ProgramStatement));
    }

    [Fact]
    public void TheLog_SaysWhatWasPublishedAndWhoSigned()
    {
        var (summary, details) = AuditWords.Describe("CentreDocument", AuditAction.Added,
            """{"Kind":{"new":"ProgramStatement"},"Version":{"new":3},"Title":{"new":"Our program statement"}}""", null);
        Assert.Equal("Document published to families: Program statement, version 3", summary);
        Assert.Equal(["Title: Our program statement"], details);

        (summary, details) = AuditWords.Describe("DocumentAcknowledgement", AuditAction.Added, """{"SignedByName":{"new":"Ana Test"}}""", "Parent handbook, version 1");
        Assert.Equal("Document signed by a family: Parent handbook, version 1", summary);
        Assert.Equal(["Signed by: Ana Test"], details);
    }
}
