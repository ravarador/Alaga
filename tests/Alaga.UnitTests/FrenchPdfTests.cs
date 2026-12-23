using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Enrollment;
using Alaga.Web.Incidents;
using Alaga.Web.Inspection;
using Alaga.Web.Localization;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using UglyToad.PdfPig;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.4, task 4: the PDFs in the reader's language. Each is made in the language of the
/// page that asks for it: the signed incident report and enrollment forms in the family's, as they
/// sign; the inspection pack, the posting notice and the yearly analysis in the manager's. The
/// French is read back from the PDF itself, so the font draws the accents. In English nothing
/// changes (the existing tests for each PDF check that).
/// </summary>
public class FrenchPdfTests
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static string Text(byte[] pdf, out string? title)
    {
        using var document = PdfDocument.Open(pdf);
        title = document.Information.Title;
        return string.Join("\n", document.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
    }

    // The text is read word by word, so its no-break spaces come back as plain ones.
    private static string Spaced(string text) => string.Join(" ", text.Split([' ', '\u00a0'], StringSplitOptions.RemoveEmptyEntries));

    private static IncidentPdfContent Incident() => new(
        Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001"), "Centre Soleil", "Élodie Gagnon", new DateOnly(2024, 9, 14), Ontario,
        new DateTimeOffset(2026, 12, 7, 15, 15, 0, TimeSpan.Zero), "Cour, près de la glissoire", "Elle a glissé.",
        "Paume gauche éraflée", "Lavée et pansée", "Sam",
        "Grace Mensah", new DateTimeOffset(2026, 12, 7, 15, 20, 0, TimeSpan.Zero),
        null, null, "Chloé Gagnon", "Mère", "chloe@famille.test", new DateTimeOffset(2026, 12, 7, 22, 30, 0, TimeSpan.Zero));

    [Fact]
    public void TheIncidentReport_SignedByAFrenchFamily_IsInFrench_WithTheAccentsDrawn()
    {
        var pdf = Languages.In(Languages.French, () => IncidentPdfMaker.Make(Incident()));

        var text = Text(pdf, out var title);
        Assert.Equal("Rapport d'incident : Élodie Gagnon", title);
        foreach (var expected in new[]
        {
            "Rapport d'incident", "Élodie Gagnon, né(e) le 14 septembre 2024",
            "Quand c'est arrivé 7 décembre 2026 à 10 h 15 HNE", "Blessure Paume gauche éraflée",
            "Premiers soins donnés Lavée et pansée",
            "Signé par la famille Chloé Gagnon (Mère) a lu ce rapport et l'a signé électroniquement dans Alaga le 7 décembre 2026 à 17 h 30 HNE, connecté(e) en tant que chloe@famille.test.",
            "Élodie Gagnon, rapport d'incident, page 1 sur 1",
        })
        {
            Assert.Contains(Spaced(expected), text, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("Incident report", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheEnrollmentForms_AreInFrench()
    {
        var form = new EnrollmentForm
        {
            Id = Guid.Parse("bbbbbbbb-0000-4000-8000-000000000002"), ChildFirstName = "Élodie", ChildLastName = "Gagnon", ChildPreferredName = "Lolo",
            ChildDateOfBirth = new DateOnly(2024, 9, 14), Allergies = "Arachides", AllergyIsSevere = true,
            PeopleJson = EnrollmentFormRules.Serialize([new EnrollmentPerson("Chloé Gagnon", "Mère", "416 555 0100", null, true, true, true)]),
            PhotosAllowed = true, SkinProductsAllowed = false,
            SignedAtUtc = new DateTimeOffset(2026, 12, 7, 22, 30, 0, TimeSpan.Zero), SignedByName = "Chloé Gagnon",
        };

        var parts = Languages.In(Languages.French, () => EnrollmentFormRules.PdfParts(
            form, "Centre Soleil", Provinces.Ontario, "Les Abeilles", new DateOnly(2027, 1, 4), CareDays.Monday | CareDays.Thursday, "chloe@famille.test", Ontario));

        var text = string.Join("\n", parts.Select(p => p.Text));
        foreach (var expected in new[]
        {
            "Formulaires d'inscription", "Élodie Gagnon (dit Lolo)", "14 septembre 2024", "Les Abeilles, à partir du 4 janvier 2027, ",
            "Arachides (peut causer une réaction grave)", "Besoins médicaux\nAucune", "Chloé Gagnon (Mère)",
            "416 555 0100. tuteur ou tutrice, contact d'urgence, peut venir chercher l'enfant.",
            "Le centre peut photographier l'enfant et partager les photos avec la famille\nOui",
            "(Règl. de l'Ont. 137/15, alinéa 40 (4) a))\nNon",
            "Chloé Gagnon a confirmé que ces formulaires sont exacts et les a signés électroniquement dans Alaga le 7 décembre 2026 à 17 h 30 HNE, connecté(e) en tant que chloe@famille.test.",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
        // The same form in English is as before.
        var english = Languages.In(Languages.English, () => EnrollmentFormRules.PdfParts(
            form, "Centre Soleil", Provinces.Ontario, "Les Abeilles", new DateOnly(2027, 1, 4), CareDays.Monday | CareDays.Thursday, "chloe@famille.test", Ontario));
        Assert.Contains("Les Abeilles, from January 4, 2027, ", string.Join("\n", english.Select(p => p.Text)), StringComparison.Ordinal);
        Assert.Contains("Arachides (can cause a severe reaction)", string.Join("\n", english.Select(p => p.Text)), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePostingNotice_IsInFrench_HolidaysIncluded()
    {
        var posting = SeriousOccurrenceRules.Posting(new DateOnly(2026, 12, 18), recorded: true);
        var notice = new NoticeRow(Guid.NewGuid(), "Un enfant a quitté la cour.", "La barrière est verrouillée.", DateTimeOffset.UtcNow, "Dana Director");

        var (parts, pdf) = Languages.In(Languages.French, () =>
        {
            var p = SeriousOccurrenceRules.NoticeParts("Centre Soleil", SeriousOccurrenceCategory.MissingOrUnsupervised, "Missing, child found",
                new DateOnly(2026, 12, 10), null, notice, posting);
            return (p, IncidentPdfMaker.Make(p, "Avis", "Centre Soleil", DateTimeOffset.UtcNow, "Centre Soleil, avis d'incident grave"));
        });

        Assert.Equal(
            [
                "Avis d'incident grave", "Centre Soleil",
                "Type d'incident grave", "Catégorie 4 : Enfant disparu ou temporairement sans surveillance (Disparu, enfant retrouvé)",
                "Date de l'incident", "jeudi 10 décembre 2026",
                "Déclaré au ministère", "Pas encore",
                "Résumé du rapport", "Un enfant a quitté la cour.",
                "Mesures prises", "La barrière est verrouillée.",
                "Période d'affichage",
                "Affiché le vendredi 18 décembre 2026. Le laisser affiché jusqu'à la fin du mardi 5 janvier 2027 : "
                + "10 jours ouvrables après le jour de l'affichage, sans compter les fins de semaine, Jour de Noël (25 décembre) ou Jour de l'An (1er janvier), "
                + "comme l'exige l'alinéa 38 (1) c) du Règl. de l'Ont. 137/15.",
                "Affiché en application de l'alinéa 38 (1) c) du Règl. de l'Ont. 137/15. Préparé par Dana Director avec Alaga.",
            ],
            parts.Select(p => p.Text));
        Assert.Contains("Centre Soleil, avis d'incident grave, page 1 sur 1", Text(pdf, out _), StringComparison.Ordinal);
    }

    [Fact]
    public void TheYearlyAnalysis_IsInFrench()
    {
        var aware = new DateTimeOffset(2026, 3, 3, 15, 15, 0, TimeSpan.Zero);
        IReadOnlyList<AnalysedOccurrence> year =
        [
            new(Guid.NewGuid(), SeriousOccurrenceCategory.UnplannedDisruption, "Fire", new DateOnly(2026, 3, 3), new TimeOnly(10, 15), aware, aware.AddHours(30),
                "Alarme.", "Évacuation.", ["Inspection faite."]),
        ];

        var parts = Languages.In(Languages.French, () => OccurrenceAnalysisRules.Parts(new YearAnalysis(
            Guid.NewGuid(), "Centre Soleil", "America/Toronto", 2026, year, OccurrenceAnalysisRules.Summarise(year), null, [])));

        var text = string.Join("\n", parts.Select(p => p.Text));
        foreach (var expected in new[]
        {
            "Incidents graves en 2026 : analyse annuelle", "1 incident grave.", "Catégorie 5 : Interruption imprévue des services : 1",
            "Catégorie 5 : Interruption imprévue des services (Incendie) : 1", "mars : 1", "De 9 h à midi : 1",
            "Dans les 24 heures : 0\nAprès les 24 heures : 1", "1 a été déclaré au ministère après les 24 heures.", "Pas encore rédigé.",
            "mardi 3 mars 2026 : Catégorie 5", "Ce qui s'est passé : Alarme.\nCe qui a été fait immédiatement : Évacuation.\nDéclaré après les 24 heures.\nMises à jour : Inspection faite.",
        })
        {
            Assert.Contains(expected, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheRoomPack_IsInFrench()
    {
        var day = new DateOnly(2026, 11, 19);
        var (bees, maya, kai, grace) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        DateTimeOffset At(int hour) => TimesheetRules.UtcOf(day, new TimeOnly(hour, 0), Ontario);
        (AttendanceRecord, string?) Event(AttendanceKind kind, DateTimeOffset at, Guid? child = null, Guid? member = null, Guid? room = null, string? note = null) =>
            (new AttendanceRecord(Guid.NewGuid(), kind, at, at, child, member, room, null), note);
        var names = new Dictionary<Guid, string> { [maya] = "Élodie Gagnon", [kai] = "Kai Roy", [grace] = "Grace Lee", [bees] = "Les Abeilles" };
        var (title, lines, parts) = Languages.In(Languages.French, () =>
        {
            var (children, staff, _) = RoomPackRules.Attendance(bees, _ => bees,
                [
                    Event(AttendanceKind.ChildCheckedIn, At(8), maya, room: bees),
                    Event(AttendanceKind.ChildCheckedOut, At(16), maya),
                    Event(AttendanceKind.ChildAbsent, At(7), kai, note: "Malade"),
                    Event(AttendanceKind.StaffSignedIn, At(7), member: grace, room: bees),
                    Event(AttendanceKind.StaffSignedOut, At(17), member: grace),
                ],
                id => names[id], id => names[id], id => names[id], Ontario);
            var pack = new RoomPack(Guid.NewGuid(), "Les Abeilles", "Centre Soleil", day, day, [new RoomPackDay(day, [], [], [], [], [], [])]);
            return (RoomPackRules.Title(pack), children.Concat(staff).ToList(), RoomPackRules.Parts(pack));
        });

        Assert.Equal("Les Abeilles : dossiers, 19 novembre 2026", title);
        Assert.Equal(
            ["Kai Roy absent(e) : Malade.", "8 h 00 : arrivée de Élodie Gagnon.", "16 h 00 : départ de Élodie Gagnon.",
             "7 h 00 : Grace Lee signe son arrivée.", "17 h 00 : Grace Lee signe son départ."],
            lines);
        Assert.Equal(["Les Abeilles : dossiers, 19 novembre 2026", "Centre Soleil"], parts.Take(2).Select(p => p.Text));
        Assert.StartsWith("Chaque jour : la présence des enfants", parts[2].Text, StringComparison.Ordinal);
        Assert.Equal(["jeudi 19 novembre 2026", "Rien de consigné."], parts.Skip(3).Select(p => p.Text));
    }
}
