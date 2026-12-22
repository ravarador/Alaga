using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Shared.Observations;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Documents;
using Alaga.Web.Enrollment;
using Alaga.Web.Inspection;
using Alaga.Web.Localization;
using Alaga.Web.Planner;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;
using Alaga.Web.Setup;
using Alaga.Web.Staff;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 5: what the app asks of a centre, and the words it asks in, follow the centre's
/// province. The pages themselves are read by the browser test that visits each one as a Calgary centre.
/// </summary>
public class ProvinceWordingTests
{
    private static readonly DateOnly Today = new(2027, 2, 10);
    private static readonly TimeZoneInfo Edmonton = TimeZoneInfo.FindSystemTimeZoneById("America/Edmonton");

    /// <summary>Words that belong to Ontario's rules, in English and French.</summary>
    public static readonly IReadOnlyList<string> OntarioWords =
    [
        "Ontario", "O. Reg.", "Règl. de l'Ont.", "137/15", "Ministry", "ministry", "Ministère", "ministère", "Child Care Licensing System", "CCLS",
        "College", "l'Ordre", "RECE", "EPEI", "erious occurrence", "ncident grave", "ncidents graves", "rogram statement", "noncé de programme",
        "How does learning happen", "Comment apprend-on",
    ];

    private static EnrollmentForm SignedForm() => new()
    {
        Id = Guid.NewGuid(), ChildFirstName = "Ava", ChildLastName = "Lind", ChildDateOfBirth = new DateOnly(2025, 4, 2),
        PeopleJson = EnrollmentFormRules.Serialize([new EnrollmentPerson("Kim Lind", "Mother", "403 555 0100", null, true, true, true)]),
        PhotosAllowed = true, SkinProductsAllowed = true, SignedAtUtc = new DateTimeOffset(2027, 1, 7, 22, 30, 0, TimeSpan.Zero), SignedByName = "Kim Lind",
    };

    private static IEnumerable<string?> EveryTextFor(string province)
    {
        yield return ObservationRules.ShowsLabel(province);
        yield return ObservationRules.SupportsLabel(province);
        yield return ObservationRules.One(province);
        yield return ObservationRules.About("Ava", province);
        yield return ObservationRules.Summary([ObservationRules.For(province)[1]], 1, province);
        foreach (var text in ObservationRules.Check(null, null, (LearningFoundation)1024, Today, province)
            .Concat(PlannerRules.Check(new PlannedActivityInput(null, null, null, (LearningFoundation)1024), Today, province))
            .Concat(ObservationRules.For(province).Select(ObservationRules.Describe)))
        {
            yield return text;
        }

        var held = new[] { (SafetyDrillKind.FireDrill, new DateOnly(2026, 11, 3)) };
        var drills = DrillRules.Statuses(held, Today, province);
        yield return DrillRules.Keeping(province);
        foreach (var text in drills.SelectMany(d => new[] { d.Text, d.Source })
            .Concat(InspectionRules.DrillGaps(drills, new DateOnly(2026, 11, 1), Today).Select(g => g.Text)))
        {
            yield return text;
        }

        yield return ImmunizationRules.StateOf(null, null, Today, province).Text;
        yield return ImmunizationRules.StateOf(null, Today.AddDays(5), Today, province).Text;
        yield return ImmunizationRules.StateOf(new(ImmunizationStatus.Record, Today, null, null, DateTimeOffset.UnixEpoch, "Dana"), null, Today, province).Text;
        foreach (var text in ImmunizationRules.Check((ImmunizationStatus)99, null, Today, null, Today, province)
            .Concat(ImmunizationRules.StatusesIn(province).Select(ImmunizationRules.Describe))
            .Concat(DocumentService.KindsIn(province).Select(DocumentService.Describe)))
        {
            yield return text;
        }

        yield return InspectionRules.SleepIntervalText(province);
        yield return InspectionRules.SafetyHeading(province, 2);
        yield return InspectionRules.SafetyNoneText(province);
        yield return InspectionRules.SafetyNote(province);
        yield return WaitlistRules.PolicyHint(province);
        yield return EnrollmentFormRules.SkinProductsText(province);
        // The French name of the time zone names the province, so each is asked in its own.
        var zone = province == Provinces.Alberta ? Edmonton : TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
        foreach (var (_, text) in EnrollmentFormRules.PdfParts(SignedForm(), "Prairie Sky", province, "Poplar", Today, CareDays.Monday, "kim@lind.test", zone))
        {
            yield return text;
        }
        yield return ScheduleRules.CheckNote(province);
        yield return ProvinceTexts.FirstCentre(province);
        yield return ProvinceTexts.OpeningHours(province);
        yield return ProvinceTexts.SleepChecks(province);
        yield return ProvinceTexts.RoomSleepChecks(province);
        yield return ProvinceTexts.NoDocuments(province, "Prairie Sky");
        yield return ProvinceTexts.ChangedDocument(province);
        yield return ProvinceTexts.NoFamilyDocuments([province]);
        yield return ProvinceTexts.FamilyDocuments([province]);

        foreach (var kind in StaffService.KindsIn(province))
        {
            yield return StaffService.KindText(kind, province);
            foreach (var qualification in StaffService.QualificationsIn(province))
            {
                yield return StaffService.QualificationText(qualification, province);
                yield return StaffService.ReferenceText(qualification);
                var facts = new StaffFacts(province, kind, qualification, Today.AddMonths(-9));
                CredentialRow[] old = [.. CredentialRules.KindsIn(province).Select(k => new CredentialRow(
                    Guid.NewGuid(), k, new DateOnly(2020, 1, 1), CredentialRules.HasExpiry(k) ? new DateOnly(2023, 1, 1) : null, null, null, DateTimeOffset.UnixEpoch, "Dana"))];
                foreach (var state in CredentialRules.StatesOf(facts, [], Today).Concat(CredentialRules.StatesOf(facts, old, Today)))
                {
                    yield return state.Text;
                    yield return state.Flag;
                    yield return CredentialRules.Describe(state.Kind, province);
                    yield return CredentialRules.NextDueText(state.Kind, Today, null, province);
                }
            }
        }
    }

    [Theory]
    [InlineData(Languages.English)]
    [InlineData(Languages.French)]
    public void AnAlbertaCentre_IsNeverToldOntariosRules(string language)
    {
        var texts = Languages.In(language, () => EveryTextFor(Provinces.Alberta).OfType<string>().Distinct().ToList());

        Assert.True(texts.Count > 80, $"Only {texts.Count} texts.");
        Assert.Empty(texts.Where(t => OntarioWords.Any(w => t.Contains(w, StringComparison.Ordinal))));
        // The search finds them: Ontario's own texts have plenty.
        Assert.True(Languages.In(language, () => EveryTextFor(Provinces.Ontario).OfType<string>().Distinct().ToList())
            .Count(t => OntarioWords.Any(w => t.Contains(w, StringComparison.Ordinal))) > 20);
    }

    [Theory]
    [InlineData(Languages.English)]
    [InlineData(Languages.French)]
    public void AnOntarioCentre_IsNeverToldAlbertasRules(string language)
    {
        var texts = Languages.In(language, () => EveryTextFor(Provinces.Ontario).OfType<string>().Distinct().ToList());

        Assert.Empty(texts.Where(t => t.Contains("Alta.", StringComparison.Ordinal) || t.Contains("Alberta", StringComparison.Ordinal)
            || t.Contains("Flight", StringComparison.Ordinal) || t.Contains("Envol", StringComparison.Ordinal)));
    }

    // ---- Observations and the planner ----

    [Fact]
    public void InAlberta_AnObservationMayShowFlightsGoals_ButNeedsNone()
    {
        Assert.Equal(["Well-being", "Play and playfulness", "Communication and literacies", "Diversity and social responsibility"],
            ObservationRules.For(Provinces.Alberta).Select(ObservationRules.Describe));
        Assert.Empty(ObservationRules.Check(Today, "Built a tower.", LearningFoundation.None, Today, Provinces.Alberta));
        Assert.Empty(ObservationRules.Check(Today, "Built a tower.", LearningFoundation.PlayAndPlayfulness | LearningFoundation.WellBeing, Today, Provinces.Alberta));
        // Neither province takes the other's.
        Assert.Equal(["Choose goals from the list."], ObservationRules.Check(Today, "Built a tower.", LearningFoundation.Belonging, Today, Provinces.Alberta));
        Assert.Equal(["Choose at least one foundation it shows."], ObservationRules.Check(Today, "Built a tower.", LearningFoundation.PlayAndPlayfulness, Today, Provinces.Ontario));

        var monday = new DateOnly(2027, 2, 15);
        Assert.Empty(PlannerRules.Check(new PlannedActivityInput(monday, "Leaf rubbings", null, LearningFoundation.CommunicationAndLiteracies), Today, Provinces.Alberta));
        Assert.Equal(["Choose goals from the list."], PlannerRules.Check(new PlannedActivityInput(monday, "Leaf rubbings", null, LearningFoundation.Expression), Today, Provinces.Alberta));
        Assert.Equal(["Choose foundations from the list."], PlannerRules.Check(new PlannedActivityInput(monday, "Leaf rubbings", null, LearningFoundation.PlayAndPlayfulness), Today, Provinces.Ontario));
    }

    [Fact]
    public void AnAlbertaPortfolio_CountsTheGoals_AndThoseShownBeforeAChildMovedThere()
    {
        Assert.Equal("2 observations. 1 shared with the family.",
            ObservationRules.Summary([LearningFoundation.None, LearningFoundation.None], 1, Provinces.Alberta));
        Assert.Equal("1 observation: Well-being 0, Play and playfulness 1, Communication and literacies 0, Diversity and social responsibility 0. 0 shared with the family.",
            ObservationRules.Summary([LearningFoundation.PlayAndPlayfulness], 0, Provinces.Alberta));
        Assert.Equal("2 observations: Well-being 1, Play and playfulness 0, Communication and literacies 0, Diversity and social responsibility 0, Belonging 1. 2 shared with the family.",
            ObservationRules.Summary([LearningFoundation.Belonging | LearningFoundation.WellBeing, LearningFoundation.None], 2, Provinces.Alberta));
        Assert.Equal("Belonging, Well-being, Play and playfulness",
            ObservationRules.List(LearningFoundation.PlayAndPlayfulness | LearningFoundation.Belonging | LearningFoundation.WellBeing));
    }

    // ---- Drills ----

    [Fact]
    public void InAlberta_AFireDrillIsDueEachMonth_AndNoMissingChildDrill()
    {
        // National Fire Code – 2023 Alberta Edition, 2.8.3.2., as the City of Calgary's guide gives it.
        var held = new[] { (SafetyDrillKind.FireDrill, new DateOnly(2026, 11, 3)), (SafetyDrillKind.FireDrill, new DateOnly(2027, 1, 14)), (SafetyDrillKind.MissingChildDrill, new DateOnly(2026, 1, 1)) };

        var status = Assert.Single(DrillRules.Statuses(held, Today, Provinces.Alberta));
        Assert.Equal(
            (SafetyDrillKind.FireDrill, "Fire drill: none yet in February 2027; due by February 28.", "National Fire Code – 2023 Alberta Edition, 2.8.3.2."),
            (status.Kind, status.Text, status.Source));
        Assert.Equal(["December 2026"], status.Missed);
        Assert.Contains("at least five years (National Fire Code – 2023 Alberta Edition, Division C, 2.2.1.2.)", DrillRules.Keeping(Provinces.Alberta), StringComparison.Ordinal);
        // Months from before the code was in force (May 1, 2024) aren't counted as missed.
        Assert.Equal(["May 2024"], DrillRules.Statuses([(SafetyDrillKind.FireDrill, new DateOnly(2024, 2, 1)), (SafetyDrillKind.FireDrill, new DateOnly(2024, 6, 1))], new DateOnly(2024, 6, 5), Provinces.Alberta)[0].Missed);
        // A province Alaga has no rules for is asked for none.
        Assert.Empty(DrillRules.Statuses(held, Today, "MB"));
    }

    // ---- Immunization, documents, the inspection page ----

    [Fact]
    public void InAlberta_NoImmunizationRecordIsEverMissingOrOverdue()
    {
        foreach (var start in new DateOnly?[] { null, Today, Today.AddDays(5) })
        {
            var state = ImmunizationRules.StateOf(null, start, Today, Provinces.Alberta);
            Assert.Equal((ImmunizationAlert.None, null), (state.Alert, state.Flag));
        }
        var onFile = ImmunizationRules.StateOf(new(ImmunizationStatus.Record, new(2026, 9, 1), new(2026, 10, 1), null, DateTimeOffset.UnixEpoch, "Dana"), null, Today, Provinces.Alberta);
        Assert.Equal((ImmunizationAlert.None, "Immunization record received September 1, 2026."), (onFile.Alert, onFile.Text));

        Assert.Equal([ImmunizationStatus.Record], ImmunizationRules.StatusesIn(Provinces.Alberta));
        Assert.Empty(ImmunizationRules.Check(ImmunizationStatus.Record, Today, null, null, Today, Provinces.Alberta));
        Assert.Equal(["Choose what the centre received."], ImmunizationRules.Check(ImmunizationStatus.MedicalExemption, Today, null, null, Today, Provinces.Alberta));
        Assert.Equal(["Leave the update's day empty: none is due here."], ImmunizationRules.Check(ImmunizationStatus.Record, Today, Today.AddDays(9), null, Today, Provinces.Alberta));
    }

    [Fact]
    public void AnAlbertaCentre_KeepsNoneOfOntariosOwnRecords()
    {
        Assert.Equal([DocumentKind.ParentHandbook], DocumentService.KindsIn(Provinces.Alberta));
        Assert.False(InspectionRules.LooksAtDocuments(Provinces.Alberta));
        Assert.False(SeriousOccurrenceRules.AppliesIn(Provinces.Alberta));
        Assert.False(HazardRules.AppliesIn(Provinces.Alberta));
        Assert.False(WaitlistRules.NeedsPolicy(Provinces.Alberta));
        Assert.Equal("Incidents to report and drills (2)", InspectionRules.SafetyHeading(Provinces.Alberta, 2));
        Assert.True(ReportableIncidentRules.AppliesIn(Provinces.Alberta));

        Assert.Equal([DocumentKind.ParentHandbook, DocumentKind.ProgramStatement], DocumentService.KindsIn(Provinces.Ontario));
        Assert.True(InspectionRules.LooksAtDocuments(Provinces.Ontario));
        Assert.True(SeriousOccurrenceRules.AppliesIn(Provinces.Ontario));
        Assert.True(HazardRules.AppliesIn(Provinces.Ontario));
        Assert.True(WaitlistRules.NeedsPolicy(Provinces.Ontario));
        Assert.Equal("Serious occurrences, drills and hazards (2)", InspectionRules.SafetyHeading(Provinces.Ontario, 2));
        Assert.False(ReportableIncidentRules.AppliesIn(Provinces.Ontario));
    }

    /// <summary>In Ontario the documents pages name the program statement beside the handbook, as before.</summary>
    [Fact]
    public void TheDocumentsPages_NameTheProgramStatement_InOntarioAlone()
    {
        Assert.Equal("Main hasn't published a parent handbook or program statement yet.", ProvinceTexts.NoDocuments(Provinces.Ontario, "Main"));
        Assert.Equal("Publishing a changed handbook or program statement makes a new version, and families sign again.", ProvinceTexts.ChangedDocument(Provinces.Ontario));
        Assert.Equal("The centre hasn't published a parent handbook or program statement here yet.", ProvinceTexts.NoFamilyDocuments([Provinces.Ontario]));
        Assert.Equal("the parent handbook and program statement to read and sign.", ProvinceTexts.FamilyDocuments([Provinces.Ontario]));
        // A family with a child in each province has both kinds to read.
        Assert.Equal("the parent handbook and program statement to read and sign.", ProvinceTexts.FamilyDocuments([Provinces.Alberta, Provinces.Ontario]));

        Assert.Equal("Main hasn't published any documents yet.", ProvinceTexts.NoDocuments(Provinces.Alberta, "Main"));
        Assert.Equal("what the centre asks you to read and sign.", ProvinceTexts.FamilyDocuments([Provinces.Alberta]));
    }

    // ---- The audit log ----

    [Fact]
    public void TheLog_NamesAnAlbertaCentresRecords_InItsProvincesWords()
    {
        (string Summary, IReadOnlyList<string> Details) Log(string entity, string changes) =>
            AuditWords.Describe(entity, AuditAction.Added, changes, null, Edmonton, Provinces.Alberta);

        Assert.Contains("Flight goals: Well-being, Play and playfulness", Log("Observation", """{"Foundations":{"new":"18"}}""").Details);

        var (summary, staff) = Log("StaffMember",
            """{"FullName":{"new":"Kai Olsen"},"Kind":{"new":"Supervisor"},"Qualification":{"new":"None"},"TurnsEighteenOn":{"new":"2027-05-04"},"StandsInForSupervisor":{"new":"false"}}""");
        Assert.Contains("Kai Olsen", summary, StringComparison.Ordinal);
        Assert.Contains("Qualification: Not certified", staff);
        Assert.Contains(staff, d => d.StartsWith("Turns 18 on: ", StringComparison.Ordinal));
        Assert.DoesNotContain(staff, d => d.Contains("supervisor's place", StringComparison.Ordinal));

        var designated = AuditWords.Describe("StaffMember", AuditAction.Modified, """{"StandsInForSupervisor":{"old":"false","new":"true"}}""", "Kai Olsen", Edmonton, Provinces.Alberta);
        Assert.Contains("Takes the supervisor's place: no → yes", designated.Details);

        Assert.Contains("Criminal record check with a vulnerable sector search", string.Join(" ", Log("StaffCredential",
            """{"Kind":{"new":"VulnerableSectorCheck"},"IssuedOn":{"new":"2027-01-04"}}""") is var log ? [log.Summary, .. log.Details] : Array.Empty<string>()), StringComparison.Ordinal);
    }
}
