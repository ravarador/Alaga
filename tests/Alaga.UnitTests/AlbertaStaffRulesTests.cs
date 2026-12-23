using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Localization;
using Alaga.Web.Staff;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 7: the certificates, record checks and first aid an Alberta centre keeps, and
/// their deadlines. Section numbers are Schedule 1's of Alta. Reg. 143/2008.
/// </summary>
public class AlbertaStaffRulesTests
{
    private static readonly DateOnly Today = new(2027, 6, 15);

    /// <summary>A first day long enough ago that no grace period is running.</summary>
    private static readonly DateOnly LongAgo = new(2023, 9, 5);

    private static StaffFacts Educator(StaffQualification qualification = StaffQualification.EarlyChildhoodEducatorLevel2, DateOnly? firstDay = null, DateOnly? turnsEighteenOn = null) =>
        new(Provinces.Alberta, StaffKind.Employee, qualification, firstDay ?? LongAgo, "ECE-1024", turnsEighteenOn);

    private static CredentialRow Row(StaffCredentialKind kind, DateOnly issued, DateOnly? expires = null) =>
        new(Guid.NewGuid(), kind, issued, expires, null, null, new DateTimeOffset(issued, TimeOnly.MinValue, TimeSpan.Zero), "Dana Director");

    private static CredentialRow RecordCheck(DateOnly dated) => Row(StaffCredentialKind.VulnerableSectorCheck, dated);

    private static CredentialState State(StaffCredentialKind kind, StaffFacts facts, params CredentialRow[] rows) =>
        CredentialRules.StatesOf(facts, rows, Today).Single(s => s.Kind == kind);

    [Fact]
    public void AnAlbertaCentre_KeepsCertificatesFirstAidAndRecordChecks_AndNoOffenceDeclarations()
    {
        Assert.Equal(
            ["Early childhood educator certificate", "First aid certificate", "Criminal record check with a vulnerable sector search"],
            CredentialRules.StatesOf(Educator(), [], Today).Select(s => CredentialRules.Describe(s.Kind, s.Province)));
        Assert.Equal(CredentialRules.StatesOf(Educator(), [], Today).Select(s => s.Kind), CredentialRules.KindsIn(Provinces.Alberta));
        // Ontario's four are as they were.
        Assert.Equal(
            [StaffCredentialKind.EceRegistration, StaffCredentialKind.FirstAid, StaffCredentialKind.VulnerableSectorCheck, StaffCredentialKind.OffenceDeclaration],
            CredentialRules.KindsIn(Provinces.Ontario));
    }

    // ---- Certificates, ss. 23(1)(c), 26, 29 and 30.2 ----

    [Fact]
    public void ACertifiedEducator_NeedsTheEvidenceOnFile()
    {
        Assert.Equal(
            (CredentialAlert.None, "Level 2, with the certificate number on the Staff page."),
            State(StaffCredentialKind.EceCertificate, Educator()) is var numbered ? (numbered.Alert, numbered.Text) : default);

        var noNumber = Educator() with { QualificationReference = null };
        var missing = State(StaffCredentialKind.EceCertificate, noNumber);
        Assert.Equal((CredentialAlert.Missing, "Certificate: missing"), (missing.Alert, missing.Flag));
        Assert.Equal(
            "Recorded at Level 2, with no certificate number. The centre keeps evidence of each educator's certification (Alta. Reg. 143/2008, Schedule 1, s. 23(1)(c)).",
            missing.Text);

        var recorded = State(StaffCredentialKind.EceCertificate, noNumber, Row(StaffCredentialKind.EceCertificate, new(2024, 2, 1)));
        Assert.Equal((CredentialAlert.None, "Level 2, with no expiry date."), (recorded.Alert, recorded.Text));
    }

    [Fact]
    public void ACertificateWithAnExpiry_IsFlagged30DaysBefore()
    {
        // The province can give certificates an expiry from March 1, 2027.
        CredentialState Expiring(DateOnly on) => State(StaffCredentialKind.EceCertificate, Educator(), Row(StaffCredentialKind.EceCertificate, new(2024, 2, 1), on));

        Assert.Equal((CredentialAlert.None, "Valid until July 16, 2027."), (Expiring(Today.AddDays(31)).Alert, Expiring(Today.AddDays(31)).Text));
        Assert.Equal((CredentialAlert.DueSoon, "Certificate: due July 15, 2027"), (Expiring(Today.AddDays(30)).Alert, Expiring(Today.AddDays(30)).Flag));
        Assert.Equal(CredentialAlert.DueSoon, Expiring(Today).Alert);
        Assert.Equal(
            (CredentialAlert.Overdue, "Expired June 14, 2027: look them up on the province's website before counting them as certified."),
            (Expiring(Today.AddDays(-1)).Alert, Expiring(Today.AddDays(-1)).Text));
    }

    [Theory]
    // Six months to the day (s. 29(2)): someone who started December 15 has until June 15.
    [InlineData(2026, 12, 14, CredentialAlert.Overdue, "Not certified. Level 1 was due by June 14, 2027, six months after the first day (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)).")]
    [InlineData(2026, 12, 15, CredentialAlert.DueSoon, "Not certified yet. Level 1 is due by June 15, 2027, six months after the first day. Until they have it, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)).")]
    [InlineData(2027, 1, 15, CredentialAlert.DueSoon, null)] // 30 days left.
    [InlineData(2027, 1, 16, CredentialAlert.None, null)]
    [InlineData(2027, 6, 1, CredentialAlert.None, null)]
    public void SomeoneNew_HasSixMonthsToReachLevel1(int year, int month, int day, CredentialAlert alert, string? text)
    {
        var state = State(StaffCredentialKind.EceCertificate, Educator(StaffQualification.None, new DateOnly(year, month, day)));

        Assert.Equal(alert, state.Alert);
        if (text is not null)
        {
            Assert.Equal(text, state.Text);
        }
        // Level 1 is enough for that.
        Assert.Equal(CredentialAlert.None, State(StaffCredentialKind.EceCertificate, Educator(StaffQualification.EarlyChildhoodEducatorLevel1, new DateOnly(year, month, day))).Alert);
    }

    [Fact]
    public void WithNoFirstDayOnRecord_TheDeadlineCantBeWorkedOut_SoItIsFlagged()
    {
        var facts = Educator(StaffQualification.None) with { StartDate = null };

        var certificate = State(StaffCredentialKind.EceCertificate, facts);
        Assert.Equal(CredentialAlert.Missing, certificate.Alert);
        Assert.EndsWith("Enter their first day on the Staff page to see the date.", certificate.Text, StringComparison.Ordinal);
        var check = State(StaffCredentialKind.VulnerableSectorCheck, facts);
        Assert.Equal((CredentialAlert.Missing, "Record check: missing"), (check.Alert, check.Flag));
        Assert.EndsWith("Enter their first day on the Staff page to see the date.", check.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AProgramSupervisor_NeedsLevel3_UnlessTheCentreHasOnlyPreschoolCare()
    {
        StaffFacts Supervisor(StaffQualification qualification) => Educator(qualification) with { Kind = StaffKind.Supervisor };

        var levelTwo = State(StaffCredentialKind.EceCertificate, Supervisor(StaffQualification.EarlyChildhoodEducatorLevel2));
        Assert.Equal(
            (CredentialAlert.Missing, "A program supervisor in daycare or out-of-school care is certified at Level 3 (Alta. Reg. 143/2008, Schedule 1, s. 26(1) and (3))."),
            (levelTwo.Alert, levelTwo.Text));
        Assert.Equal(CredentialAlert.None, State(StaffCredentialKind.EceCertificate, Supervisor(StaffQualification.EarlyChildhoodEducatorLevel3)).Alert);
        Assert.Equal(CredentialAlert.None, State(StaffCredentialKind.EceCertificate, Supervisor(StaffQualification.EarlyChildhoodEducatorLevel2) with { SupervisorNeedsLevel3 = false }).Alert);
    }

    [Theory]
    [InlineData(StaffKind.StudentOrVolunteer)]
    [InlineData(StaffKind.DutyParent)]
    [InlineData(StaffKind.Other)]
    public void VolunteersAndOtherStaff_NeedNoCertificate_ButARecordCheck(StaffKind kind)
    {
        var facts = Educator(StaffQualification.None, LongAgo) with { Kind = kind };

        var certificate = State(StaffCredentialKind.EceCertificate, facts);
        Assert.Equal((false, CredentialAlert.None, "Not needed for their kind of staff."), (certificate.Needed, certificate.Alert, certificate.Text));
        // S. 25(1)(a): "each staff member and each volunteer".
        Assert.Equal(CredentialAlert.Overdue, State(StaffCredentialKind.VulnerableSectorCheck, facts).Alert);
    }

    // ---- Record checks, s. 25(1)(a) and (2) ----

    [Fact]
    public void ARecordCheck_IsNeededEveryThreeYears()
    {
        CredentialState Dated(DateOnly day) => State(StaffCredentialKind.VulnerableSectorCheck, Educator(), RecordCheck(day));

        var fine = Dated(new(2025, 1, 20));
        Assert.Equal((CredentialAlert.None, "Dated January 20, 2025; a new check is due by January 20, 2028."), (fine.Alert, fine.Text));
        var soon = Dated(new(2024, 7, 15));
        Assert.Equal((CredentialAlert.DueSoon, "A new check is due by July 15, 2027.", "Record check: due July 15, 2027"), (soon.Alert, soon.Text, soon.Flag));
        Assert.Equal(CredentialAlert.None, Dated(new(2024, 7, 16)).Alert);
        Assert.Equal(CredentialAlert.DueSoon, Dated(Today.AddYears(-3)).Alert);
        var late = Dated(Today.AddYears(-3).AddDays(-1));
        Assert.Equal(
            (CredentialAlert.Overdue, "A new check was due by June 14, 2027: one is needed every three years (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a))."),
            (late.Alert, late.Text));
    }

    [Theory]
    [InlineData(-30, "2030-05-16")] // Dated before the first day: three years from the check.
    [InlineData(0, "2030-06-15")]
    [InlineData(1, "2030-06-15")] // Brought in during the eight weeks: three years from the first day.
    [InlineData(56, "2030-06-15")]
    [InlineData(57, "2030-08-11")] // A later one counts from its own day.
    public void TheThreeYears_CountFromTheCheck_OrFromTheFirstDayWhenItCameDuringTheGrace(int daysAfterTheFirst, string due)
    {
        var firstDay = new DateOnly(2027, 6, 15);

        Assert.Equal(DateOnly.Parse(due), AlbertaStaffRules.NextRecordCheckDue(firstDay, firstDay.AddDays(daysAfterTheFirst)));
        Assert.Equal(firstDay.AddYears(3), AlbertaStaffRules.NextRecordCheckDue(null, firstDay));
    }

    [Theory]
    [InlineData(-57, CredentialAlert.Overdue, "None on file. It was due by June 14, 2027 (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).")]
    [InlineData(-56, CredentialAlert.DueSoon, "None on file. Due by June 15, 2027, eight weeks after the first day. Until it is in, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).")]
    [InlineData(0, CredentialAlert.DueSoon, "None on file. Due by August 10, 2027, eight weeks after the first day. Until it is in, they may not be alone with children (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).")]
    [InlineData(10, CredentialAlert.None, null)] // Hasn't started yet.
    public void SomeoneNew_HasEightWeeksToBringTheCheck_AndIsFlaggedFromTheFirstDay(int firstDayFromToday, CredentialAlert alert, string? text)
    {
        var state = State(StaffCredentialKind.VulnerableSectorCheck, Educator(firstDay: Today.AddDays(firstDayFromToday)));

        Assert.Equal(alert, state.Alert);
        if (text is not null)
        {
            Assert.Equal(text, state.Text);
        }
    }

    [Fact]
    public void ACheckMoreThanSixMonthsOldOnTheFirstDay_IsNoCheck()
    {
        var firstDay = Today.AddDays(-7); // June 8, 2027
        Assert.False(AlbertaStaffRules.WasTooOld(new(2026, 12, 8), firstDay));
        Assert.True(AlbertaStaffRules.WasTooOld(new(2026, 12, 7), firstDay));
        Assert.False(AlbertaStaffRules.WasTooOld(new(2010, 1, 1), null));

        var state = State(StaffCredentialKind.VulnerableSectorCheck, Educator(firstDay: firstDay), RecordCheck(new(2026, 12, 7)));
        Assert.Equal(CredentialAlert.DueSoon, state.Alert);
        Assert.StartsWith("The one on file, dated December 7, 2026, was more than six months old on the first day (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)). Due by August 3, 2027,", state.Text, StringComparison.Ordinal);
        Assert.Equal(CredentialAlert.None, State(StaffCredentialKind.VulnerableSectorCheck, Educator(firstDay: firstDay), RecordCheck(new(2026, 12, 8))).Alert);
    }

    [Fact]
    public void SomeoneUnder18_NeedsTheCheckByTheirBirthday_OrTheEightWeeksIfLater()
    {
        // S. 25(1)(a) asks an adult for one; until they are one, they are never alone with children anyway.
        var birthday = Today.AddDays(100);
        var state = State(StaffCredentialKind.VulnerableSectorCheck, Educator(firstDay: LongAgo, turnsEighteenOn: birthday));
        Assert.Equal(CredentialAlert.None, state.Alert);
        Assert.Equal(
            "Under 18 until September 23, 2027, so never alone with children (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a) and (1.1)). They need a check by that day.",
            state.Text);
        Assert.Equal(CredentialAlert.DueSoon, State(StaffCredentialKind.VulnerableSectorCheck, Educator(firstDay: LongAgo, turnsEighteenOn: Today.AddDays(30))).Alert);
        Assert.Equal(CredentialAlert.None, State(StaffCredentialKind.VulnerableSectorCheck, Educator(turnsEighteenOn: birthday) with { StartDate = null }).Alert);

        Assert.Equal(birthday, AlbertaStaffRules.FirstRecordCheckDue(LongAgo, birthday));
        Assert.Equal(Today.AddDays(56), AlbertaStaffRules.FirstRecordCheckDue(Today, Today.AddDays(20)));
    }

    [Fact]
    public void AParentVolunteersCheck_MentionsTheProvincesExemption()
    {
        var state = State(StaffCredentialKind.VulnerableSectorCheck, Educator(StaffQualification.None) with { Kind = StaffKind.DutyParent });

        Assert.EndsWith("The province can exempt a preschool care program for its parent volunteers (s. 25(2.1)).", state.Text, StringComparison.Ordinal);
    }

    // ---- First aid, s. 25(1)(b) ----

    [Fact]
    public void FirstAid_IsntAskedOfEachPerson_ButOneAboutToExpireIsFlagged()
    {
        var none = State(StaffCredentialKind.FirstAid, Educator());
        Assert.Equal((false, CredentialAlert.None), (none.Needed, none.Alert));

        CredentialState Until(DateOnly expires, bool shortOfFirstAid = false) =>
            State(StaffCredentialKind.FirstAid, Educator() with { ShortOfFirstAid = shortOfFirstAid }, Row(StaffCredentialKind.FirstAid, new(2024, 6, 1), expires));
        Assert.Equal((CredentialAlert.None, "Valid until July 16, 2027."), (Until(Today.AddDays(31)).Alert, Until(Today.AddDays(31)).Text));
        Assert.Equal((CredentialAlert.DueSoon, "Expires July 15, 2027."), (Until(Today.AddDays(30)).Alert, Until(Today.AddDays(30)).Text));
        // An expired one matters only while the centre is short.
        Assert.Equal(CredentialAlert.None, Until(Today.AddDays(-1)).Alert);
        Assert.Equal(CredentialAlert.Overdue, Until(Today.AddDays(-1), shortOfFirstAid: true).Alert);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    public void OneInTwoEducators_NeedsFirstAid_RoundedUp(int educators, int needed) =>
        Assert.Equal(needed, AlbertaStaffRules.FirstAidNeeded(educators));

    [Fact]
    public void TheCentresLines_SayWhereItStands_AndWhatIsMissing()
    {
        var fine = Assert.Single(AlbertaStaffRules.CentreLines(educators: 5, withFirstAid: 3, needsSupervisor: true, hasSupervisor: true));
        Assert.Equal((false, "First aid: valid certificates on file for 3 of 5 educators; at least 3 needed (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b))."), (fine.IsProblem, fine.Text));

        var problems = AlbertaStaffRules.CentreLines(educators: 5, withFirstAid: 2, needsSupervisor: true, hasSupervisor: false);
        Assert.Equal(
            [
                "No program supervisor at Level 3 is on staff. Daycare and out-of-school care must employ one (Alta. Reg. 143/2008, Schedule 1, s. 26(1) and (3)).",
                "First aid: valid certificates on file for 2 of 5 educators; at least 3 needed (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).",
            ],
            problems.Select(p => p.Text));
        Assert.All(problems, p => Assert.True(p.IsProblem));

        // A preschool-only centre needs no supervisor (s. 26), and one with no educators yet has nothing to count.
        Assert.Empty(AlbertaStaffRules.CentreLines(educators: 0, withFirstAid: 0, needsSupervisor: false, hasSupervisor: false));
    }

    // ---- Alone with children, ss. 25(2), 29(2) and 30.2(2) ----

    [Fact]
    public void WhoMayBeAlone_WhileTheyAreNew_HasTheCheckAndACertificate()
    {
        var firstDay = Today.AddDays(-20);
        var check = RecordCheck(firstDay.AddDays(-30));
        bool MayBeAlone(StaffFacts facts, params CredentialRow[] rows) => AlbertaStaffRules.MayBeAlone(facts, rows, Today);

        Assert.True(MayBeAlone(Educator(StaffQualification.EarlyChildhoodEducatorLevel1, firstDay), check));
        Assert.False(MayBeAlone(Educator(StaffQualification.EarlyChildhoodEducatorLevel1, firstDay)));
        Assert.False(MayBeAlone(Educator(StaffQualification.None, firstDay), check));
        Assert.False(MayBeAlone(Educator(StaffQualification.EarlyChildhoodEducatorLevel1, firstDay), RecordCheck(firstDay.AddMonths(-7))));
        // A volunteer needs the check alone.
        Assert.True(MayBeAlone(Educator(StaffQualification.None, firstDay) with { Kind = StaffKind.StudentOrVolunteer }, check));

        // Someone who has been there longer, or whose first day isn't on record, isn't told apart by
        // what nobody typed in: the Staff page flags that. Someone under 18 always is.
        Assert.True(MayBeAlone(Educator(StaffQualification.None, LongAgo)));
        Assert.True(MayBeAlone(Educator(StaffQualification.None) with { StartDate = null }));
        Assert.False(MayBeAlone(Educator(StaffQualification.EarlyChildhoodEducatorLevel3, LongAgo, turnsEighteenOn: Today.AddDays(1)), check));
        Assert.True(MayBeAlone(Educator(StaffQualification.EarlyChildhoodEducatorLevel3, LongAgo, turnsEighteenOn: Today), check));
    }

    // ---- Recording one ----

    [Fact]
    public void RecordingACertificate_TakesAnExpiryOrNone_AndOnlyTheProvincesKindsAreTaken()
    {
        IReadOnlyList<string> Check(StaffCredentialKind kind, DateOnly? expires = null) =>
            CredentialRules.Check(new CredentialInput(kind, new DateOnly(2027, 6, 1), expires, null, null), Today, Provinces.Alberta);

        Assert.Empty(Check(StaffCredentialKind.EceCertificate));
        Assert.Empty(Check(StaffCredentialKind.EceCertificate, new DateOnly(2030, 6, 1)));
        Assert.Equal(["The expiry must come after the day on the credential."], Check(StaffCredentialKind.EceCertificate, new DateOnly(2027, 6, 1)));
        Assert.Empty(Check(StaffCredentialKind.VulnerableSectorCheck));
        Assert.Equal(["Enter the day the certificate expires, as printed on it."], Check(StaffCredentialKind.FirstAid));
        Assert.Equal(["Choose the credential."], Check(StaffCredentialKind.EceRegistration, new DateOnly(2030, 6, 1)));
        Assert.Equal(["Choose the credential."], Check(StaffCredentialKind.OffenceDeclaration));
        Assert.Equal(["Choose the credential."],
            CredentialRules.Check(new CredentialInput(StaffCredentialKind.EceCertificate, Today, null, null, null), Today, Provinces.Ontario));
    }

    [Fact]
    public void TheForm_SaysWhenTheNextCheckWillBeDue()
    {
        Assert.Equal(
            "A new check will be due by June 1, 2030 (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).",
            CredentialRules.NextDueText(StaffCredentialKind.VulnerableSectorCheck, new(2027, 6, 1), LongAgo, Provinces.Alberta));
        Assert.Equal(
            "A check has to be dated no more than six months before the first day (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(a)).",
            CredentialRules.NextDueText(StaffCredentialKind.VulnerableSectorCheck, new(2027, 1, 1), new(2027, 8, 1), Provinces.Alberta));
        Assert.Null(CredentialRules.NextDueText(StaffCredentialKind.EceCertificate, Today, LongAgo, Provinces.Alberta));
        Assert.Equal(
            "A new check will be due by June 1, 2032, and a declaration each year before then (O. Reg. 137/15, s. 62).",
            CredentialRules.NextDueText(StaffCredentialKind.VulnerableSectorCheck, new(2027, 6, 1), LongAgo, Provinces.Ontario));
    }

    [Fact]
    public void InFrench_TheSameRulesRead()
    {
        var (states, line, kind) = Languages.In(Languages.French, () =>
            (CredentialRules.StatesOf(Educator(StaffQualification.None, Today) with { QualificationReference = null }, [], Today).Select(s => s.Text).ToList(),
             AlbertaStaffRules.CentreLines(5, 2, needsSupervisor: false, hasSupervisor: false).Single().Text,
             CredentialRules.Describe(StaffCredentialKind.EceCertificate, Provinces.Alberta)));

        Assert.Equal(
            [
                "Pas encore certifié. Le niveau 1 est requis au plus tard le 15 décembre 2027, six mois après le premier jour. D'ici à ce qu'elle l'obtienne, cette personne ne peut pas être seule avec des enfants (Alta. Reg. 143/2008, Schedule 1, ss. 29(2) and 30.2(2)).",
                "Aucun au dossier. Tout le monde n'en a pas besoin : au moins un éducateur sur deux doit en avoir un (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).",
                "Aucune au dossier. Due au plus tard le 10 août 2027, huit semaines après le premier jour. D'ici à ce qu'elle soit fournie, cette personne ne peut pas être seule avec des enfants (Alta. Reg. 143/2008, Schedule 1, s. 25(2)).",
            ],
            states);
        Assert.Equal("Secourisme : certificats valides au dossier pour 2 éducateurs sur 5; il en faut au moins 3 (Alta. Reg. 143/2008, Schedule 1, s. 25(1)(b)).", line);
        Assert.Equal("Certificat d'éducateur de la petite enfance", kind);
    }
}
