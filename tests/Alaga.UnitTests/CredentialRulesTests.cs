using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Localization;
using Alaga.Web.Staff;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 3.3, task 1: the staff credential rules from O. Reg. 137/15 (ss. 54, 58, 60 and 62),
/// and what a credential to record needs.
/// </summary>
public class CredentialRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);

    private static CredentialRow Row(StaffCredentialKind kind, DateOnly issued, DateOnly? expires = null, int recordedDaysAgo = 0) =>
        new(Guid.NewGuid(), kind, issued, expires, null, null, new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero).AddDays(-recordedDaysAgo), "Dana Director");

    private static CredentialState State(StaffCredentialKind kind, StaffKind staffKind, StaffQualification qualification, DateOnly? start, params CredentialRow[] rows) =>
        CredentialRules.StatesOf(new(Provinces.Ontario, staffKind, qualification, start), rows, Today).Single(s => s.Kind == kind);

    private static CredentialState Educator(StaffCredentialKind kind, params CredentialRow[] rows) =>
        State(kind, StaffKind.Employee, StaffQualification.RegisteredEarlyChildhoodEducator, new DateOnly(2024, 1, 8), rows);

    [Fact]
    public void ARecordedCredential_NeedsItsDay_AndAnExpiryOnlyWhenItHasOne()
    {
        Assert.Equal(["Choose the credential."], CredentialRules.Check(new CredentialInput(null, Today, null, null, null), Today, Provinces.Ontario));
        Assert.Equal(["Enter the day: certified on.", "Enter the day the certificate expires, as printed on it."],
            CredentialRules.Check(new CredentialInput(StaffCredentialKind.FirstAid, null, null, null, null), Today, Provinces.Ontario));
        Assert.Equal(["The day on the credential can't be in the future.", "The expiry must come after the day on the credential."],
            CredentialRules.Check(new CredentialInput(StaffCredentialKind.FirstAid, Today.AddDays(1), Today, null, null), Today, Provinces.Ontario));
        Assert.Equal(["Enter the day the registration is due for renewal, as the College shows it."],
            CredentialRules.Check(new CredentialInput(StaffCredentialKind.EceRegistration, Today, null, null, null), Today, Provinces.Ontario));
        Assert.Equal(["A check or a declaration has no expiry to enter: Alaga works out when the next is due."],
            CredentialRules.Check(new CredentialInput(StaffCredentialKind.VulnerableSectorCheck, Today, Today.AddYears(5), null, null), Today, Provinces.Ontario));
        Assert.Equal([$"The number can be at most {StaffCredential.MaxReferenceLength} characters.", $"The note can be at most {StaffCredential.MaxNoteLength} characters."],
            CredentialRules.Check(new CredentialInput(StaffCredentialKind.OffenceDeclaration, Today, null, new string('1', 101), new string('n', 501)), Today, Provinces.Ontario));
        Assert.Empty(CredentialRules.Check(new CredentialInput(StaffCredentialKind.FirstAid, Today.AddYears(-1), Today.AddYears(2), " 12345 ", null), Today, Provinces.Ontario));
        Assert.Empty(CredentialRules.Check(new CredentialInput(StaffCredentialKind.VulnerableSectorCheck, Today, null, null, null), Today, Provinces.Ontario));
    }

    [Fact]
    public void FirstAid_ExpiresOnItsDay_AndIsDueSoonFor30DaysBefore()
    {
        // s. 58(2): needed by staff counted toward the ratios and the supervisor.
        var missing = Educator(StaffCredentialKind.FirstAid);
        Assert.Equal((true, CredentialAlert.Missing, "First aid: missing"), (missing.Needed, missing.Alert, missing.Flag));
        Assert.Contains("s. 58(2)", missing.Text);

        Assert.Equal(CredentialAlert.None, Educator(StaffCredentialKind.FirstAid, Row(StaffCredentialKind.FirstAid, new(2024, 1, 31), Today.AddDays(31))).Alert);
        var soon = Educator(StaffCredentialKind.FirstAid, Row(StaffCredentialKind.FirstAid, new(2024, 1, 31), Today.AddDays(30)));
        Assert.Equal((CredentialAlert.DueSoon, "Expires January 6, 2027.", "First aid: due January 6, 2027"), (soon.Alert, soon.Text, soon.Flag));
        Assert.Equal(CredentialAlert.DueSoon, Educator(StaffCredentialKind.FirstAid, Row(StaffCredentialKind.FirstAid, new(2024, 1, 31), Today)).Alert);
        var expired = Educator(StaffCredentialKind.FirstAid, Row(StaffCredentialKind.FirstAid, new(2024, 1, 31), Today.AddDays(-1)));
        Assert.Equal((CredentialAlert.Overdue, "First aid: overdue"), (expired.Alert, expired.Flag));

        // The latest certificate stands, even when an older one was recorded after it.
        var renewed = Educator(StaffCredentialKind.FirstAid,
            Row(StaffCredentialKind.FirstAid, new(2024, 1, 31), Today.AddDays(-1), recordedDaysAgo: 0),
            Row(StaffCredentialKind.FirstAid, new(2026, 11, 30), new(2029, 11, 30), recordedDaysAgo: 3));
        Assert.Equal((CredentialAlert.None, "Valid until November 30, 2029."), (renewed.Alert, renewed.Text));

        // A cook doesn't count toward the ratios: not needed.
        var cook = State(StaffCredentialKind.FirstAid, StaffKind.Other, StaffQualification.None, null);
        Assert.Equal((false, CredentialAlert.None), (cook.Needed, cook.Alert));
        Assert.True(State(StaffCredentialKind.FirstAid, StaffKind.Supervisor, StaffQualification.None, null).Needed);
    }

    [Fact]
    public void ACheck_IsDueEveryFiveYears_WithADeclarationInEachYearBetween()
    {
        Assert.Equal(new DateOnly(2027, 3, 1), CredentialRules.NextCheckDue(new(2022, 3, 1)));
        Assert.Equal(new DateOnly(2027, 3, 16), CredentialRules.NextDeclarationDue(new(2026, 3, 1)));

        // s. 60(1): none before starting is missing; someone starting within 30 days is due soon.
        Assert.Equal(CredentialAlert.Missing, Educator(StaffCredentialKind.VulnerableSectorCheck).Alert);
        var starting = State(StaffCredentialKind.VulnerableSectorCheck, StaffKind.Employee, StaffQualification.None, Today.AddDays(20));
        Assert.Equal((CredentialAlert.DueSoon, Today.AddDays(20)), (starting.Alert, starting.DueOn));
        Assert.Equal(CredentialAlert.None, State(StaffCredentialKind.VulnerableSectorCheck, StaffKind.Employee, StaffQualification.None, Today.AddDays(40)).Alert);

        // A check from 2022: the new one is due by its fifth anniversary.
        var check = Row(StaffCredentialKind.VulnerableSectorCheck, new(2022, 3, 1));
        var vsc = Educator(StaffCredentialKind.VulnerableSectorCheck, check);
        Assert.Equal((CredentialAlert.None, new DateOnly(2027, 3, 1)), (vsc.Alert, vsc.DueOn));

        // With no declaration since the check, one was due 15 days after the check's first anniversary.
        var overdue = Educator(StaffCredentialKind.OffenceDeclaration, check);
        Assert.Equal((CredentialAlert.Overdue, new DateOnly(2023, 3, 16)), (overdue.Alert, overdue.DueOn));
        Assert.Null(overdue.Latest);

        // A declaration signed in March 2026: the next is due March 16, 2027, after the new check (due March 1), so none is needed.
        var lastYear = Educator(StaffCredentialKind.OffenceDeclaration, check, Row(StaffCredentialKind.OffenceDeclaration, new(2026, 3, 1)));
        Assert.Equal((false, CredentialAlert.None, (DateOnly?)null), (lastYear.Needed, lastYear.Alert, lastYear.DueOn));
        Assert.StartsWith("Not needed before the new check, due by March 1, 2027", lastYear.Text);

        // A check from 2024 and a declaration on December 15, 2025: the next is due December 30, 2026, within 30 days;
        // one signed January 1, 2026 is due January 16, 2027, 40 days on.
        var recent = Row(StaffCredentialKind.VulnerableSectorCheck, new(2024, 1, 1));
        var due = Educator(StaffCredentialKind.OffenceDeclaration, recent, Row(StaffCredentialKind.OffenceDeclaration, new(2025, 12, 15)));
        Assert.Equal((CredentialAlert.DueSoon, new DateOnly(2026, 12, 30), "Offence declaration: due December 30, 2026"), (due.Alert, due.DueOn, due.Flag));
        var later = Educator(StaffCredentialKind.OffenceDeclaration, recent, Row(StaffCredentialKind.OffenceDeclaration, new(2026, 1, 1)));
        Assert.Equal((CredentialAlert.None, new DateOnly(2027, 1, 16)), (later.Alert, later.DueOn));

        // A declaration from before the latest check doesn't count.
        var older = Educator(StaffCredentialKind.OffenceDeclaration, Row(StaffCredentialKind.VulnerableSectorCheck, new(2026, 6, 1)),
            Row(StaffCredentialKind.OffenceDeclaration, new(2025, 12, 1)));
        Assert.Equal((CredentialAlert.None, new DateOnly(2027, 6, 16), (CredentialRow?)null), (older.Alert, older.DueOn, older.Latest));

        // Resource consultants aren't flagged (UNVERIFIED which sections cover them).
        Assert.False(State(StaffCredentialKind.VulnerableSectorCheck, StaffKind.ResourceConsultant, StaffQualification.None, null).Needed);
        Assert.True(State(StaffCredentialKind.VulnerableSectorCheck, StaffKind.StudentOrVolunteer, StaffQualification.None, null).Needed);
    }

    [Fact]
    public void ARegistration_IsNeededByARegisteredEarlyChildhoodEducatorOnly()
    {
        var missing = Educator(StaffCredentialKind.EceRegistration);
        Assert.Equal((true, CredentialAlert.Missing, "RECE registration: missing"), (missing.Needed, missing.Alert, missing.Flag));
        var renewal = Educator(StaffCredentialKind.EceRegistration, Row(StaffCredentialKind.EceRegistration, new(2026, 1, 15), new(2026, 12, 31)));
        Assert.Equal((CredentialAlert.DueSoon, "Renewal due December 31, 2026."), (renewal.Alert, renewal.Text));
        var lapsed = Educator(StaffCredentialKind.EceRegistration, Row(StaffCredentialKind.EceRegistration, new(2025, 1, 15), new(2025, 12, 31)));
        Assert.Equal(CredentialAlert.Overdue, lapsed.Alert);
        Assert.Contains("College's public register", lapsed.Text);

        var notQualified = State(StaffCredentialKind.EceRegistration, StaffKind.Employee, StaffQualification.None, null);
        Assert.Equal((false, CredentialAlert.None, (string?)null), (notQualified.Needed, notQualified.Alert, notQualified.Flag));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    public void TheDemoStaff_HaveWhatTheyNeed_ButLiamsFirstAidIsDueSoon_AndJordansHasExpired(int daysLater)
    {
        // Milestone 3.3, task 3: the demo credentials, as the seeder adds them on a day, looked at
        // that day and ten days later. Staff start a year before the demo data is added. Jordan's
        // first aid expired 10 days before, for the 3.6 inspection checklist (Milestone 3.6, task 4).
        var seededOn = Today;
        var today = seededOn.AddDays(daysLater);
        var flagged = new List<string>();
        foreach (var member in Alaga.Data.Demo.DemoData.Staff)
        {
            var rows = Alaga.Data.Demo.DemoData.StaffCredentials.Where(c => c.StaffId == member.Id)
                .Select(c => new CredentialRow(c.Id, c.Kind, seededOn.AddDays(-c.IssuedDaysAgo), c.ExpiresInDays is { } d ? seededOn.AddDays(d) : null,
                    c.Reference, null, DateTimeOffset.UnixEpoch, "Demo data"))
                .ToList();
            var states = CredentialRules.StatesOf(new(Provinces.Ontario, member.Kind, member.Qualification, seededOn.AddYears(-1)), rows, today);
            Assert.DoesNotContain(states, s => s.Alert == CredentialAlert.Missing);
            flagged.AddRange(states.Where(s => s.Flag is not null).Select(s => $"{member.FullName}: {s.Flag}"));
        }
        Assert.Equal([$"Liam Fraser: First aid: due {CredentialRules.Day(seededOn.AddDays(20))}", "Jordan Lee: First aid: overdue"], flagged);
    }

    // ---- In French (Milestone 4.4, task 5c) ----

    [Fact]
    public void FlagsAndStates_ReadInFrench_WhileFrenchIsChosen()
    {
        // A flag is worded as it is shown, so in the language shown then.
        var missing = Educator(StaffCredentialKind.FirstAid);
        var (missingFlag, missingText, soonFlag, soonText, problems) = Languages.In(Languages.French, () =>
        {
            var soon = Educator(StaffCredentialKind.FirstAid, Row(StaffCredentialKind.FirstAid, new(2024, 1, 31), Today.AddDays(30)));
            return (missing.Flag, Educator(StaffCredentialKind.FirstAid).Text, soon.Flag, soon.Text,
                CredentialRules.Check(new CredentialInput(StaffCredentialKind.FirstAid, null, null, null, null), Today, Provinces.Ontario));
        });
        Assert.Equal("Secourisme : manquant", missingFlag);
        Assert.StartsWith("Aucun au dossier. Le par. 58(2) du Règl. de l'Ont. 137/15", missingText);
        Assert.Equal("Secourisme : dû le 6 janvier 2027", soonFlag);
        Assert.Equal("Expire le 6 janvier 2027.", soonText);
        Assert.Equal(["Entrez la date : certifié le.", "Entrez la date d'expiration du certificat, telle qu'elle y est imprimée."], problems);
        Assert.Equal("First aid: missing", Languages.In(Languages.English, () => missing.Flag));
    }
}
