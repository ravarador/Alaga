using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Incidents;
using Alaga.Web.Localization;
using Alaga.Web.Safety;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>Alberta plan, task 8: what a portable emergency record needs, its words, and the sheet to print.</summary>
public class EmergencyRecordTests
{
    private static readonly DateTimeOffset Made = new(2026, 12, 22, 16, 5, 0, TimeSpan.Zero); // 10:05 in Calgary

    private static readonly EmergencyPerson Mother = new("Ana Santos", "Mother", "403-555-0101");
    private static readonly EmergencyPerson Father = new("Daniel Santos", "Father", null, MayNotPickUp: true);
    private static readonly EmergencyPerson Neighbour = new("Ben Okafor", "Neighbour", "587-555-0102");

    private static EmergencyRecord Record(
        string name = "Maya Santos", IReadOnlyList<EmergencyPerson>? parents = null, IReadOnlyList<EmergencyPerson>? contacts = null,
        IReadOnlyList<EmergencyHealthNote>? health = null, string? immunization = null, string? goesBy = null, DateOnly? startsOn = null) =>
        new(Guid.NewGuid(), name, goesBy, new DateOnly(2024, 9, 14), startsOn, parents ?? [Mother], contacts ?? [Neighbour], health ?? [], immunization,
            (parents ?? [Mother]).Concat(contacts ?? [Neighbour]).Where(p => p.MayNotPickUp).ToList());

    private static CentreEmergencyRecords Centre(params EmergencyRoom[] rooms) =>
        new(Guid.NewGuid(), "Sunrise Calgary", Provinces.Alberta, "America/Edmonton", rooms);

    [Fact]
    public void OnlyAlberta_AsksForTheRecords_AndItsNumbersAreOnThem()
    {
        Assert.Equal([Provinces.Alberta], Provinces.All.Where(EmergencyRecordRules.AppliesIn));
        Assert.Equal(
            [("Ambulance, fire or police", "911"), ("Poison control centre", "1-800-332-1414")],
            EmergencyRecordRules.Numbers(Provinces.Alberta).Select(n => (n.Name, n.Number)));
        Assert.Empty(EmergencyRecordRules.Numbers(Provinces.Ontario));
        Assert.Equal(
            ["Ambulance, pompiers ou police : 911", "Centre antipoison : 1-800-332-1414"],
            Languages.In("fr", () => EmergencyRecordRules.Numbers(Provinces.Alberta).Select(EmergencyRecordWords.Describe).ToList()));
    }

    [Fact]
    public void ARecord_NeedsAParentAndSomeoneElse_EachWithAPhoneNumber()
    {
        Assert.Empty(EmergencyRecordRules.Missing(Record()));
        // One number for each is enough: a second parent without one is no gap.
        Assert.Empty(EmergencyRecordRules.Missing(Record(parents: [Father, Mother])));

        Assert.Equal(["a parent's phone number"], EmergencyRecordRules.Missing(Record(parents: [Father])));
        Assert.Equal(["a parent's phone number"], EmergencyRecordRules.Missing(Record(parents: [Mother with { Phone = " " }])));
        Assert.Equal(["the emergency contact's phone number"], EmergencyRecordRules.Missing(Record(contacts: [Neighbour with { Phone = null }])));
        Assert.Equal(
            ["a parent's name and phone number", "an emergency contact who isn't a parent"],
            EmergencyRecordRules.Missing(Record(parents: [], contacts: [])));
        // No allergies, no immunization note and a child who hasn't started aren't gaps.
        Assert.Empty(EmergencyRecordRules.Missing(Record(startsOn: new DateOnly(2027, 1, 4))));
    }

    [Fact]
    public void ACentresGaps_AreListedRoomByRoom_WithWhatIsMissing_InBothLanguages()
    {
        var records = Centre(
            new EmergencyRoom(Guid.NewGuid(), "Bears", [Record("Ava Test"), Record("Ben Test", contacts: [])]),
            new EmergencyRoom(null, "No room yet", [Record("Cal Test", parents: [Father], contacts: [], startsOn: new DateOnly(2027, 1, 4))]));

        Assert.Equal(3, records.Total);
        Assert.Equal(
            [
                ("Ben Test", "Bears", null, "Missing: an emergency contact who isn't a parent."),
                ("Cal Test", "No room yet", new DateOnly(2027, 1, 4), "Missing: a parent's phone number; an emergency contact who isn't a parent."),
            ],
            records.Gaps.Select(g => (g.ChildName, g.RoomName, g.StartsOn, g.Text)));

        Assert.Equal(
            "Il manque : le numéro de téléphone d'un parent ou tuteur; un contact d'urgence autre qu'un parent ou tuteur.",
            Languages.In("fr", () => Centre(new EmergencyRoom(null, "", [Record(parents: [Father], contacts: [])])).Gaps.Single().Text));
    }

    [Fact]
    public void TheSheet_HasEverythingTheRegulationAsksFor_AndTheNumbersToCall()
    {
        var child = Record(
            "Élodie Gagnon", [Mother, Father], [Neighbour],
            [new EmergencyHealthNote("Allergy", "Peanuts", true, "EpiPen in the red bag, then call 911."), new EmergencyHealthNote("Medical condition", "Asthma", false, null)],
            "Record received March 3, 2026. Up to date at 18 months", "Lolo", new DateOnly(2027, 1, 4));

        var pdf = EmergencySheetMaker.Make(Centre(new EmergencyRoom(Guid.NewGuid(), "Bears", [child])), Made);

        using var document = PdfDocument.Open(pdf);
        Assert.Equal("Emergency records: Bears", document.Information.Title);
        var page = Assert.Single(document.GetPages());
        Assert.Equal((792, 612), (page.Width, page.Height));
        var text = string.Join(" ", page.GetWords().Select(w => w.Text));
        foreach (var expected in new[] { "Emergency records: Bears", "Sunrise Calgary", "Ambulance, fire or police: 911", "Poison control centre: 1-800-332-1414" })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }

        var pieces = Assert.Single(EmergencySheetMaker.Pages(Centre(new EmergencyRoom(Guid.NewGuid(), "Bears", [child])), Made)).Pieces;
        string Column(int column) => string.Join(" ", pieces.Where(p => p.Column == column).Select(p => p.Text));
        Assert.Equal("Child Élodie Gagnon Goes by Lolo Born September 14, 2024 Starts January 4, 2027 Never release to Daniel Santos (Father)", Column(0));
        Assert.Equal("Parents Ana Santos (Mother) 403-555-0101 Daniel Santos (Father), may not pick up No phone number on file", Column(1));
        Assert.Equal("Emergency contacts Ben Okafor (Neighbour) 587-555-0102", Column(2));
        Assert.Equal(
            "Allergies and health Allergy: Peanuts (severe) EpiPen in the red bag, then call 911. Medical condition: Asthma Immunization: Record received March 3, 2026. Up to date at 18 months",
            Column(3));
        // A severe allergy and who must never be given the child stand out.
        Assert.Equal(
            ["Never release to Daniel Santos", "(Father)", "Daniel Santos (Father), may not", "pick up", "Allergy: Peanuts (severe)"],
            pieces.Where(p => p.Look == EmergencySheetMaker.Look.Warning).Select(p => p.Text));
        Assert.Contains(pieces, p => p.Text == "Sunrise Calgary, Bears, page 1 of 1. Made December 22, 2026 at 10:05 AM ABT.");
    }

    [Fact]
    public void AChildWithNothingOnFile_SaysSoInEveryColumn()
    {
        var pieces = Assert.Single(EmergencySheetMaker.Pages(Centre(new EmergencyRoom(null, "No room yet", [Record(parents: [], contacts: [])])), Made)).Pieces;

        Assert.Equal(
            ["Parents None on file", "Emergency contacts None on file", "Allergies and health No allergies or other health needs on file"],
            Enumerable.Range(1, 3).Select(column => string.Join(" ", pieces.Where(p => p.Column == column).Select(p => p.Text))));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    public void EveryPage_HasItsHeadingsAndNumbers_FitsThePaper_AndKeepsAChildTogether(string language)
    {
        // Each child's texts carry the child's own mark, to see where they went.
        EmergencyRecord Child(int n) => new(
            Guid.NewGuid(), $"Bartholomew-Alexander Montgomery-Featherstonehaugh c{n:D2}", $"Bart c{n:D2}", new DateOnly(2024, 1, 1).AddDays(n), null,
            [new($"Christophina Montgomery-Featherstonehaugh c{n:D2}", "Mother", $"403-555-01{n:D2} c{n:D2}"), new($"Maximilian c{n:D2}", "Father", null)],
            [new($"Persephone c{n:D2}", "Neighbour", $"587-555-01{n:D2} c{n:D2}")],
            Enumerable.Range(0, n % 4).Select(i => new EmergencyHealthNote("Allergy", $"Number {i} c{n:D2}", i == 0, $"Give the medicine in the red bag, then call the parents c{n:D2}")).ToList(),
            n % 2 == 0 ? $"Up to date c{n:D2}" : null, []);
        var bears = new EmergencyRoom(Guid.NewGuid(), "Bears", Enumerable.Range(1, 14).Select(Child).ToList());
        var foxes = new EmergencyRoom(Guid.NewGuid(), "Foxes", Enumerable.Range(20, 2).Select(Child).ToList());

        Languages.In(language, () =>
        {
            var pages = EmergencySheetMaker.Pages(Centre(bears, foxes), Made);

            // Each room starts a new page and counts its own.
            Assert.Equal(["Foxes 1/1"], pages.Where(p => p.RoomName == "Foxes").Select(p => $"{p.RoomName} {p.Number}/{p.Of}"));
            var bearPages = pages.Where(p => p.RoomName == "Bears").ToList();
            Assert.True(bearPages.Count > 1);
            Assert.Equal(Enumerable.Range(1, bearPages.Count), bearPages.Select(p => p.Number));
            Assert.All(bearPages, p => Assert.Equal(bearPages.Count, p.Of));

            foreach (var page in pages)
            {
                Assert.Contains(page.Pieces, p => p.Look == EmergencySheetMaker.Look.Title && p.Text.Contains(page.RoomName, StringComparison.Ordinal));
                var numbers = page.Pieces.Where(p => p.Look == EmergencySheetMaker.Look.Number).ToList();
                Assert.Equal(["911", "1-800-332-1414"], numbers.Select(p => p.Text.Split(' ')[^1]));
                using var numberFont = EmergencySheetMaker.FontFor(EmergencySheetMaker.Look.Number);
                Assert.True(numbers[0].X + numberFont.MeasureText(numbers[0].Text) + 20 < numbers[1].X);
                Assert.Equal([0, 1, 2, 3], page.Pieces.Where(p => p.Look == EmergencySheetMaker.Look.Heading).Select(p => p.Column!.Value));
                foreach (var piece in page.Pieces)
                {
                    // Inside the margins, and inside its column.
                    using var font = EmergencySheetMaker.FontFor(piece.Look);
                    var right = piece.X + font.MeasureText(piece.Text);
                    var limit = piece.Column is { } column and < 3
                        ? page.Pieces.First(p => p.Look == EmergencySheetMaker.Look.Heading && p.Column == column + 1).X
                        : EmergencySheetMaker.PageWidth - 36;
                    Assert.True(right <= limit, $"\"{piece.Text}\" ends at {right}, past {limit}");
                    Assert.InRange(piece.Y, 36, EmergencySheetMaker.PageHeight - 36);
                }
                // Nothing in the table runs into the lines at the foot of the page.
                var foot = page.Pieces.Where(p => p.Look == EmergencySheetMaker.Look.Small).Min(p => p.Y);
                Assert.All(page.Pieces.Where(p => p.Column is not null), p => Assert.True(p.Y < foot - 8, $"\"{p.Text}\" at {p.Y}, foot at {foot}"));
            }

            foreach (var (room, child) in bears.Children.Select(c => (bears, c)).Concat(foxes.Children.Select(c => (foxes, c))))
            {
                var mark = child.ChildName[^3..];
                var on = Assert.Single(pages, p => p.Pieces.Any(t => t.Text.Contains(mark, StringComparison.Ordinal)));
                Assert.Equal(room.Name, on.RoomName);
                // The name, the other name, three people, their two numbers, and health: none lost.
                var marks = on.Pieces.Count(t => t.Text.Contains(mark, StringComparison.Ordinal));
                Assert.Equal(7 + (2 * child.Health.Count) + (child.Immunization is null ? 0 : 1), marks);
            }
            return true;
        });
    }

    [Fact]
    public void ARecordLongerThanAPage_GoesOnOverThePage_WithNothingLost()
    {
        var notes = Enumerable.Range(1, 60).Select(i => new EmergencyHealthNote("Allergy", $"Note{i:D2}", false, null)).ToList();
        var room = new EmergencyRoom(Guid.NewGuid(), "Bears", [Record("Ava Test"), Record("Ben Test", health: notes), Record("Cal Test")]);

        var pages = EmergencySheetMaker.Pages(Centre(room), Made);

        Assert.True(pages.Count >= 3);
        Assert.Equal(
            notes.Select(n => $"Allergy: {n.Name}"),
            pages.SelectMany(p => p.Pieces).Where(p => p.Text.StartsWith("Allergy: Note", StringComparison.Ordinal)).Select(p => p.Text));
        Assert.Equal(["Ava Test", "Ben Test", "Cal Test"], pages.SelectMany(p => p.Pieces).Where(p => p.Look == EmergencySheetMaker.Look.Name).Select(p => p.Text));
        Assert.Equal(pages.Count, PdfDocument.Open(EmergencySheetMaker.Make(Centre(room), Made)).NumberOfPages);
    }

    [Fact]
    public void InFrench_TheSheetIsInFrench_WithTheAccentsDrawn()
    {
        var room = new EmergencyRoom(Guid.NewGuid(), "Les Oursons", [Record("Élodie Gagnon", health: [new EmergencyHealthNote("Allergie", "Arachides", true, null)])]);

        var pdf = Languages.In("fr", () => EmergencySheetMaker.Make(Centre(room), Made));

        using var document = PdfDocument.Open(pdf);
        Assert.Equal("Dossiers d'urgence : Les Oursons", document.Information.Title);
        var text = string.Join(" ", document.GetPage(1).GetWords().Select(w => w.Text));
        foreach (var expected in new[]
        {
            "Dossiers d'urgence : Les Oursons", "Centre antipoison : 1-800-332-1414", "Né(e) le 14 septembre 2024", "Allergie : Arachides (grave)",
            "Sunrise Calgary, Les Oursons, page 1 sur 1. Fiche créée le 22 décembre 2026 à 10 h 05",
        })
        {
            // The text is read word by word, so its no-break spaces come back as plain ones.
            Assert.Contains(expected.Replace('\u00a0', ' '), text, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("Emergency", text, StringComparison.Ordinal);
    }
}
