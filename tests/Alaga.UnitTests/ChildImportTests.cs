using System.Text;
using Alaga.Data.Entities;
using Alaga.Web.Children.Import;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.1, task 3: reading a spreadsheet saved as CSV, the way Excel writes it.</summary>
public class CsvFileTests
{
    [Fact]
    public void QuotedFields_KeepTheirCommasQuotesAndLineBreaks()
    {
        var rows = CsvFile.Read("a,b,c\r\n\"Santos, Maya\",\"She said \"\"hi\"\"\",\"line one\nline two\"\r\nnext,row,here\r\n");

        Assert.Equal(3, rows.Count);
        Assert.Equal(["Santos, Maya", "She said \"hi\"", "line one\nline two"], rows[1].Cells);
        // The quoted line break makes the next row start on line 4 of the file.
        Assert.Equal((1, 2, 4), (rows[0].Line, rows[1].Line, rows[2].Line));
    }

    [Fact]
    public void EmptyLines_AndRowsOfEmptyCells_AreSkipped_ButKeepLineNumbersRight()
    {
        var rows = CsvFile.Read("a,b\n\n,,\nx,y");

        Assert.Equal(2, rows.Count);
        Assert.Equal(4, rows[1].Line);
    }

    [Fact]
    public void Semicolons_AreTheSeparator_WhenTheHeaderUsesThem()
    {
        var rows = CsvFile.Read("First name;Last name;Allergies\nMaya;Santos;\"Eggs; milk\"\n");

        Assert.Equal(["Maya", "Santos", "Eggs; milk"], rows[1].Cells);
    }

    [Fact]
    public void Utf8WithAByteOrderMark_AndWindows1252_BothReadAccents()
    {
        var utf8 = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Chloé,Côté")).ToArray();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var ansi = Encoding.GetEncoding(1252).GetBytes("Chloé,Côté");

        Assert.Equal("Chloé,Côté", CsvFile.Decode(utf8));
        Assert.Equal("Chloé,Côté", CsvFile.Decode(ansi));
    }
}

/// <summary>Milestone 1.1, task 3: the children spreadsheet's columns and rows.</summary>
public class ChildImportFileTests
{
    private static readonly DateOnly Today = new(2026, 12, 4);

    private static readonly string Header = string.Join(",", ChildImportFile.Columns);

    private static ImportedFile Read(string text, string province = Provinces.Ontario) => ChildImportFile.Read(Encoding.UTF8.GetBytes(text), Today, province);

    private static string Row(params (string Column, string Value)[] cells) =>
        string.Join(",", ChildImportFile.Columns.Select(c => cells.FirstOrDefault(x => x.Column == c).Value ?? ""));

    [Fact]
    public void TheTemplate_ReadsBackAsOneGoodChild()
    {
        var file = ChildImportFile.Read(Encoding.UTF8.GetBytes(ChildImportFile.Template()), Today, Provinces.Ontario);

        Assert.Null(file.Error);
        var row = Assert.Single(file.Rows);
        Assert.Empty(row.Problems);
        Assert.Equal(("Maya", "Santos", new DateOnly(2025, 2, 4), "Busy Bees"), (row.FirstName, row.LastName, row.DateOfBirth, row.RoomName));
        Assert.Equal(["Ana Santos", "Rosa Santos"], row.Contacts.Select(c => c.FullName));
        Assert.True(row.Contacts[0].IsGuardian);
        Assert.Equal(PickupPermission.MayPickUp, row.Contacts[0].Pickup);
        // An emergency contact isn't on the pickup list until a director adds them.
        Assert.Equal((false, true, PickupPermission.NotOnPickupList), (row.Contacts[1].IsGuardian, row.Contacts[1].IsEmergencyContact, row.Contacts[1].Pickup));
        Assert.Equal(
            [(HealthAlertKind.Allergy, "Peanuts", true), (HealthAlertKind.Allergy, "Eggs", false), (HealthAlertKind.MedicalCondition, "Asthma", false), (HealthAlertKind.DietaryNeed, "No pork", false)],
            row.Alerts.Select(a => (a.Kind, a.Name, a.IsSevere)));
    }

    [Fact]
    public void TheSampleSpreadsheet_HasFortyGoodChildrenInFourRooms()
    {
        var file = ChildImportFile.Read(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "TestData", "sample-children-40.csv")), Today, Provinces.Ontario);

        Assert.Null(file.Error);
        Assert.Equal(40, file.Rows.Count);
        Assert.All(file.Rows, r => Assert.Empty(r.Problems));
        Assert.Equal(["Busy Bees", "Kinder Club", "Little Explorers", "Tiny Steps"], file.Rows.Select(r => r.RoomName!).Distinct().Order());
        Assert.Contains(file.Rows, r => r.FirstName == "Chloé" && r.LastName == "Roy" && r.PreferredName == "Coco");
    }

    [Fact]
    public void MissingRequiredColumns_AreNamed()
    {
        var file = Read("First name,Surname,Birthday\nMaya,Santos,2025-02-04\n");

        Assert.Equal(
            "The first line must hold the column headings. Missing: \"Last name\", \"Date of birth\". Download the template to see them.",
            file.Error);
        Assert.Equal(["Surname", "Birthday"], file.IgnoredColumns);
    }

    [Fact]
    public void Headings_MatchWhateverTheirCase_AndInAnyOrder()
    {
        var file = Read("date of birth,LAST NAME,first name,Shoe size\n2025-02-04,Santos,Maya,5\n");

        var row = Assert.Single(file.Rows);
        Assert.Empty(row.Problems);
        Assert.Equal("Maya Santos", row.DisplayName);
        Assert.Equal(["Shoe size"], file.IgnoredColumns);
    }

    [Theory]
    [InlineData("2025-02-04")]
    [InlineData("2025/02/04")]
    [InlineData("February 4, 2025")]
    [InlineData("Feb 4, 2025")]
    [InlineData("4 Feb 2025")]
    [InlineData("4-Feb-2025")]
    [InlineData("2025-02-04 00:00:00")]
    public void Dates_InWordsOrYearFirst_AreRead(string value)
    {
        var problems = new List<string>();

        Assert.Equal(new DateOnly(2025, 2, 4), ChildImportFile.ReadDate(value, "Date of birth", required: true, problems));
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("02/04/2025")]
    [InlineData("4/2/2025")]
    [InlineData("next Tuesday")]
    public void AmbiguousOrUnreadableDates_AreRefused(string value)
    {
        var problems = new List<string>();

        Assert.Null(ChildImportFile.ReadDate(value, "Date of birth", required: true, problems));
        Assert.Equal($"\"{value}\" in Date of birth isn't a date we can read. Write it as year-month-day, for example 2025-02-04.", Assert.Single(problems));
    }

    [Fact]
    public void ABadRow_IsReportedByLineNumber_AndTheOthersAreFine()
    {
        var file = Read(string.Join("\n",
            Header,
            Row(("First name", "Maya"), ("Last name", "Santos"), ("Date of birth", "2025-02-04")),
            Row(("First name", ""), ("Last name", "Okafor"), ("Date of birth", "2027-01-01"), ("Guardian 1 phone", "416-555-0101")),
            Row(("First name", "Leo"), ("Last name", "Chen"), ("Date of birth", "2010-01-01"), ("Guardian 1 name", "Wei Chen"), ("Guardian 1 email", "not-an-email"))));

        Assert.Equal([2, 3, 4], file.Rows.Select(r => r.Line));
        Assert.Empty(file.Rows[0].Problems);
        Assert.Equal(["Enter the first name.", "The date of birth can't be in the future.", "Guardian 1 has details but no name."], file.Rows[1].Problems);
        Assert.Equal(["Child care is for children under 13. Check the date of birth.", "Guardian 1's email \"not-an-email\" doesn't look like an email address."], file.Rows[2].Problems);
    }

    [Fact]
    public void AnAlbertaCentresChildOfThirteen_IsRead_ForASpecialNeed()
    {
        var text = string.Join("\n", Header,
            Row(("First name", "Ira"), ("Last name", "Test"), ("Date of birth", "2013-06-01")),
            Row(("First name", "Uma"), ("Last name", "Test"), ("Date of birth", "2012-06-01")));

        Assert.Equal(
            [[], ["Child care is for children under 13, or under 14 with a special need. Check the date of birth."]],
            Read(text, Provinces.Alberta).Rows.Select(r => r.Problems));
        Assert.All(Read(text).Rows, r => Assert.Equal(["Child care is for children under 13. Check the date of birth."], r.Problems));
    }

    [Fact]
    public void SeveralAllergies_SplitOnSemicolons_AndOneInBothColumnsIsSevere()
    {
        var file = Read(Header + "\n" + Row(
            ("First name", "Maya"), ("Last name", "Santos"), ("Date of birth", "2025-02-04"),
            ("Allergies", "\"Eggs; peanuts\""), ("Severe allergies", "Peanuts")));

        var row = Assert.Single(file.Rows);
        Assert.Equal([("Peanuts", true), ("Eggs", false)], row.Alerts.Select(a => (a.Name, a.IsSevere)));
    }

    [Fact]
    public void AGuardian_IsTheSamePersonOnASiblingsRow_ByEmail_OrElseByNameAndPhone()
    {
        var byEmail1 = new ImportedContact("Ana Santos", "Mother", "416-555-0101", "Ana@Example.com", true, false, PickupPermission.MayPickUp);
        var byEmail2 = byEmail1 with { Phone = "647-555-0000", Email = "ana@example.com" };
        var byPhone1 = byEmail1 with { Email = null, Phone = "(416) 555-0101" };
        var byPhone2 = byEmail1 with { Email = null, Phone = "416.555.0101", FullName = "ANA SANTOS" };

        Assert.Equal(byEmail1.Key, byEmail2.Key);
        Assert.Equal(byPhone1.Key, byPhone2.Key);
        Assert.NotEqual(byEmail1.Key, byPhone1.Key);
    }

    [Fact]
    public void AnExcelWorkbook_IsRefusedWithHowToSaveAsCsv()
    {
        var file = ChildImportFile.Read([0x50, 0x4B, 0x03, 0x04, 0, 0], Today, Provinces.Ontario);

        Assert.Equal("This looks like an Excel workbook. In Excel, choose File, Save As, \"CSV UTF-8\", and choose that file.", file.Error);
    }

    [Fact]
    public void AnEmptyFile_OrHeadingsOnly_AreRefused()
    {
        Assert.Equal("The file is empty.", ChildImportFile.Read([], Today, Provinces.Ontario).Error);
        Assert.Equal("The file has headings but no children.", Read(Header + "\n").Error);
    }
}

/// <summary>Milestone 1.1, task 3: only those who change a centre's children may import into it.</summary>
public class ChildImportAccessTests
{
    private static readonly Guid CentreA = new("33333333-3333-4333-8333-333333333333");

    [Theory]
    [InlineData(Role.Educator)]
    [InlineData(Role.BillingAdmin)]
    [InlineData(Role.Parent)]
    public async Task OnlyManagers_CanPreviewOrImport_AndTheDatabaseIsntTouched(Role role)
    {
        var user = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(Alaga.Web.Identity.AlagaClaims.Role, Alaga.Web.Identity.AlagaClaims.RoleValue(role, CentreA))],
            authenticationType: "Identity.Application"));
        var currentUser = new Alaga.Web.Identity.CurrentUser { User = user };
        var noDatabase = new NoDatabase();
        var importer = new ChildImportService(noDatabase, currentUser, TimeProvider.System,
            new Alaga.Web.Children.ChildrenService(noDatabase, currentUser, TimeProvider.System, TestPhotos.Links(), new TestPhotos.MemoryStore()));
        var file = Encoding.UTF8.GetBytes(ChildImportFile.Template());

        await Assert.ThrowsAsync<Alaga.Web.Children.ChildrenRefusedException>(() => importer.PreviewAsync(CentreA, file));
        await Assert.ThrowsAsync<Alaga.Web.Children.ChildrenRefusedException>(() => importer.ImportAsync(CentreA, file));
    }

    private sealed class NoDatabase : Microsoft.EntityFrameworkCore.IDbContextFactory<Alaga.Data.AlagaDbContext>
    {
        public Alaga.Data.AlagaDbContext CreateDbContext() =>
            throw new InvalidOperationException("The service opened the database before refusing.");
    }
}
