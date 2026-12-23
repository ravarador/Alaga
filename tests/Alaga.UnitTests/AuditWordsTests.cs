using System.Security.Claims;
using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Identity;

namespace Alaga.UnitTests;

/// <summary>Milestone 0.3, task 6: the audit log screen says what changed in words.</summary>
public class AuditWordsTests
{
    private static readonly Guid CentreId = new("33333333-3333-4333-8333-333333333333");

    [Fact]
    public void AddedRoom_IsNamed_WithItsSettings()
    {
        var changes = $$$"""
            {"AgeGroup":{"new":"Toddler"},"CentreId":{"new":"{{{CentreId}}}"},"CreatedAtUtc":{"new":"2026-12-02T16:00:00+00:00"},
             "Id":{"new":"aaaaaaaa-0000-4000-8000-000000000001"},"LicensedCapacity":{"new":12},"Name":{"new":"Toddler 2"},
             "OrganisationId":{"new":"22222222-2222-4222-8222-222222222222"}}
            """;

        var (summary, details) = AuditWords.Describe("Room", AuditAction.Added, changes, currentName: null);

        Assert.Equal("Added room Toddler 2", summary);
        Assert.Equal(["Age group: toddler", "Licensed capacity: 12"], details);
    }

    [Fact]
    public void ChangedRoom_ShowsOldAndNew_AndTakesItsNameFromTheRow()
    {
        var changes = """{"LicensedCapacity":{"old":12,"new":20}}""";

        var (summary, details) = AuditWords.Describe("Room", AuditAction.Modified, changes, currentName: "Toddler 2");

        Assert.Equal("Changed room Toddler 2", summary);
        Assert.Equal(["Licensed capacity: 12 → 20"], details);
    }

    [Fact]
    public void RenamedCentre_UsesTheNewName()
    {
        var changes = """{"Name":{"old":"East","new":"Eastside"}}""";

        var (summary, details) = AuditWords.Describe("Centre", AuditAction.Modified, changes, currentName: "Eastside");

        Assert.Equal("Changed centre Eastside", summary);
        Assert.Equal(["Name: East → Eastside"], details);
    }

    [Fact]
    public void AddedRole_IsNamedByTheRole()
    {
        var changes = $$$"""{"CentreId":{"new":"{{{CentreId}}}"},"Role":{"new":"Educator"},"UserId":{"new":"11111111-1111-4111-8111-111111111111"}}""";

        var (summary, details) = AuditWords.Describe("RoleAssignment", AuditAction.Added, changes, currentName: null);

        Assert.Equal("Added role Educator", summary);
        Assert.Empty(details);
    }

    [Fact]
    public void RemovedRow_ShowsItsOldValues()
    {
        var changes = """{"AgeGroup":{"old":"Infant"},"Name":{"old":"Sunbeams"}}""";

        var (summary, details) = AuditWords.Describe("Room", AuditAction.Deleted, changes, currentName: null);

        Assert.Equal("Removed room Sunbeams", summary);
        Assert.Equal(["Age group: infant"], details);
    }

    [Fact]
    public void UnknownTypeOrBrokenChanges_StillSaySomething()
    {
        Assert.Equal("Changed Widget", AuditWords.Describe("Widget", AuditAction.Modified, "not json", currentName: null).Summary);
    }

    [Fact]
    public void CentreIn_ReadsTheCentreAChangeRecords()
    {
        Assert.Equal(CentreId, AuditWords.CentreIn($$$"""{"CentreId":{"new":"{{{CentreId}}}"}}"""));
        Assert.Equal(CentreId, AuditWords.CentreIn($$$"""{"CentreId":{"old":"{{{CentreId}}}"}}"""));
        Assert.Null(AuditWords.CentreIn("""{"Name":{"new":"x"}}"""));
    }

    [Theory]
    [InlineData("""{"ProfilePhotoId":{"old":null,"new":"aaaaaaaa-0000-4000-8000-000000000001"}}""", "Photo added")]
    [InlineData("""{"ProfilePhotoId":{"old":"aaaaaaaa-0000-4000-8000-000000000001","new":"aaaaaaaa-0000-4000-8000-000000000002"}}""", "Photo replaced")]
    [InlineData("""{"ProfilePhotoId":{"old":"aaaaaaaa-0000-4000-8000-000000000001","new":null}}""", "Photo removed")]
    public void APhotoChange_IsSaidInWords_WithoutTheFileId(string changes, string expected)
    {
        var (summary, details) = AuditWords.Describe("Child", AuditAction.Modified, changes, currentName: "Maya");

        Assert.Equal("Changed child Maya", summary);
        Assert.Equal([expected], details);
    }

    [Fact]
    public void AContactAddedWithAPhoto_SaysAPhoto_NotItsId()
    {
        var changes = """{"FullName":{"new":"Ana Santos"},"ProfilePhotoId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"}}""";

        var (_, details) = AuditWords.Describe("Contact", AuditAction.Added, changes, currentName: null);

        Assert.Equal(["Photo: a photo"], details);
    }

    [Fact]
    public void AnAddedRoomWithoutARestPeriod_DoesntMentionIt()
    {
        var changes = """{"AgeGroup":{"new":"Toddler"},"LicensedCapacity":{"new":12},"Name":{"new":"Toddler 2"},"RestPeriodMinutes":{"new":null},"RestPeriodStartsAt":{"new":null}}""";

        var (_, details) = AuditWords.Describe("Room", AuditAction.Added, changes, currentName: null);

        Assert.Equal(["Age group: toddler", "Licensed capacity: 12"], details);
    }

    [Fact]
    public void OpeningHours_AreSaidInWords()
    {
        var changes = """{"ClosesAt":{"old":null,"new":"18:00:00"},"IsOpen24Hours":{"old":true,"new":false},"OpensAt":{"old":null,"new":"07:00:00"},"TimeZoneId":{"old":"America/Toronto","new":"America/Winnipeg"}}""";

        var (_, details) = AuditWords.Describe("Centre", AuditAction.Modified, changes, currentName: "Main Street");

        Assert.Equal(
        [
            "Closes: none → 6:00 PM",
            "Open 24 hours: yes → no",
            "Opens: none → 7:00 AM",
            "Time zone: Eastern time (most of Ontario) → Central daylight time (northwestern Ontario west of 90° longitude, all year)",
        ], details);
    }

    [Fact]
    public void Times_AreInTheCentresZone()
    {
        // Alberta plan, task 1: 15:00 UTC is 9:00 AM in Calgary in December 2026, and 10:00 AM in Toronto.
        var calgary = Alaga.Ratios.CentreTime.Zone("America/Edmonton");
        string[] Details(string type, AuditAction action, string changes) => [.. AuditWords.Describe(type, action, changes, "Maya Santos", calgary).Details];

        Assert.Equal(["Taken: December 7, 2026 at 9:00 AM ABT"], Details("Photo", AuditAction.Added, """{"TakenAtUtc":{"new":"2026-12-07T15:00:00+00:00"}}"""));
        Assert.Equal(["Happened: December 7, 2026 at 9:00 AM ABT"],
            Details("AttendanceEvent", AuditAction.Added, """{"Kind":{"new":"ChildCheckedIn"},"OccurredAtUtc":{"new":"2026-12-07T15:00:00+00:00"}}"""));
        Assert.Equal(["Given: December 7, 2026 at 9:00 AM ABT"], Details("MedicationDose", AuditAction.Added, """{"GivenAtUtc":{"new":"2026-12-07T15:00:00+00:00"}}"""));
        Assert.Equal(["Happened: December 7, 2026 at 9:00 AM ABT → December 7, 2026 at 9:30 AM ABT"],
            Details("Incident", AuditAction.Modified, """{"OccurredAtUtc":{"old":"2026-12-07T15:00:00+00:00","new":"2026-12-07T15:30:00+00:00"}}"""));
        Assert.Equal(["Clocked in", "At: December 7, 2026 at 9:00 AM ABT", "Reason: Forgot"],
            Details("TimePunchCorrection", AuditAction.Added, """{"Kind":{"new":"ClockIn"},"AtUtc":{"new":"2026-12-07T15:00:00+00:00"},"Reason":{"new":"Forgot"}}"""));
        var nap = Details("ReportEntry", AuditAction.Added, """{"Kind":{"new":"Nap"},"StartedAtUtc":{"new":"2026-12-07T19:00:00+00:00"},"EndedAtUtc":{"new":"2026-12-07T20:30:00+00:00"},"OccurredAtUtc":{"new":"2026-12-07T20:31:00+00:00"}}""");
        Assert.Contains("1:00", nap[0], StringComparison.Ordinal);
        Assert.Equal("Recorded: December 7, 2026 at 2:31 PM ABT", nap[1]);
    }

    [Fact]
    public void AParentsOwnCheckIn_SaysSo_AndSoDoesTheSettingThatAllowsIt()
    {
        // Gaps in the plan, task 3. The account that recorded it is the entry's own name.
        Assert.Equal(
            ["Happened: December 7, 2026 at 8:05 AM EST", "By the parent, on their own phone at the door"],
            AuditWords.Describe("AttendanceEvent", AuditAction.Added,
                $$$"""{"Kind":{"new":"ChildCheckedIn"},"OccurredAtUtc":{"new":"2026-12-07T13:05:00+00:00"},"RecordedByContactId":{"new":"{{{Guid.NewGuid()}}}"}}""", "Maya Santos").Details);

        Assert.Equal(["Parents check children in and out: no → yes"],
            AuditWords.Describe("Centre", AuditAction.Modified, """{"ParentsCheckIn":{"old":false,"new":true}}""", currentName: "Main Street").Details);
        Assert.Empty(AuditWords.Describe("Centre", AuditAction.Added, """{"ParentsCheckIn":{"new":false}}""", currentName: "Main Street").Details);
    }

    [Fact]
    public void Owner_SeesEverything_DirectorTheirCentres()
    {
        Assert.Null(AuditLogAccess.CentresFor(WithRoles((Role.Owner, null))));
        Assert.Equal([CentreId], AuditLogAccess.CentresFor(WithRoles((Role.Director, CentreId))));
    }

    private static ClaimsPrincipal WithRoles(params (Role Role, Guid? CentreId)[] roles) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                .. roles.Select(r => new Claim(AlagaClaims.Role, AlagaClaims.RoleValue(r.Role, r.CentreId))),
            ],
            authenticationType: "Identity.Application"));

    [Fact]
    public void AMenuItem_IsNamedByItsFood_WithItsDayAndMeal()
    {
        // Milestone 1.3, task 3.
        var added = $$$"""
            {"CentreId":{"new":"{{{CentreId}}}"},"CreatedAtUtc":{"new":"2026-12-04T16:00:00+00:00"},"Date":{"new":"2026-12-07"},
             "Food":{"new":"Chicken, rice and peas"},"Id":{"new":"aaaaaaaa-0000-4000-8000-000000000001"},"Meal":{"new":"AfternoonSnack"},
             "OrganisationId":{"new":"22222222-2222-4222-8222-222222222222"}}
            """;
        var (summary, details) = AuditWords.Describe("MenuItem", AuditAction.Added, added, currentName: null);
        Assert.Equal("Added menu item Chicken, rice and peas", summary);
        Assert.Equal(["Day: Monday, December 7, 2026", "Meal: Afternoon snack"], details);

        var changed = """{"Food":{"old":"Pasta","new":"Lentil soup"}}""";
        (summary, details) = AuditWords.Describe("MenuItem", AuditAction.Modified, changed, currentName: null);
        Assert.Equal("Changed menu item Lentil soup", summary);
        Assert.Equal(["Food: Pasta → Lentil soup"], details);
    }

    [Fact]
    public void AReportSent_SaysWhoseAndWhichDay_AndHowItWent()
    {
        // Milestone 1.3, task 4.
        var scheduled = $$$"""
            {"CentreId":{"new":"{{{CentreId}}}"},"ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000002"},"Date":{"new":"2026-12-07"},
             "EmailCount":{"new":2},"EntryCount":{"new":5},"IsScheduled":{"new":true},"SentAtUtc":{"new":"2026-12-07T22:30:00+00:00"}}
            """;
        var (summary, details) = AuditWords.Describe("ReportSend", AuditAction.Added, scheduled, currentName: "Maya Santos");
        Assert.Equal("Daily report sent: Maya Santos, Monday, December 7, 2026", summary);
        Assert.Equal(["Sent by the scheduled send", "Entries: 5", "Emailed to 2 guardians"], details);

        var byHand = """{"Date":{"new":"2026-12-07"},"EmailCount":{"new":0},"EntryCount":{"new":1},"IsScheduled":{"new":false}}""";
        (summary, details) = AuditWords.Describe("ReportSend", AuditAction.Added, byHand, currentName: null);
        Assert.Equal("Daily report sent: a child, Monday, December 7, 2026", summary);
        Assert.Equal(["Entries: 1", "Not emailed (no guardian email on file, or they turned these emails off): on their page only"], details);
    }

    [Fact]
    public void ASupplyAlertSent_SaysWhoseAndHowItWent()
    {
        // Milestone 1.3, task 5.
        var changes = $$$"""
            {"CentreId":{"new":"{{{CentreId}}}"},"ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000002"},
             "EmailCount":{"new":1},"ReportEntryId":{"new":"aaaaaaaa-0000-4000-8000-000000000009"},"SentAtUtc":{"new":"2026-12-07T20:05:00+00:00"}}
            """;
        var (summary, details) = AuditWords.Describe("SupplyAlertSend", AuditAction.Added, changes, currentName: "Maya Santos");
        Assert.Equal("Supply alert sent: Maya Santos", summary);
        Assert.Equal(["Emailed to 1 guardian"], details);

        (summary, details) = AuditWords.Describe("SupplyAlertSend", AuditAction.Added, """{"EmailCount":{"new":0}}""", currentName: null);
        Assert.Equal("Supply alert sent: a child", summary);
        Assert.Equal(["Not emailed (no guardian email on file, or they turned these emails off): on their page only"], details);
    }

    [Fact]
    public void APhotoUpdate_SaysWhose_HowManyPhotos_AndWhoWasEmailed()
    {
        // Milestone 1.5, task 3.
        var changes = $$$"""
            {"CentreId":{"new":"{{{CentreId}}}"},"ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000002"},"EmailCount":{"new":1},
             "PhotoCount":{"new":3},"PreviousSendId":{"new":null},"SentAtUtc":{"new":"2026-12-07T15:05:00+00:00"},"UpToUtc":{"new":"2026-12-07T15:00:00+00:00"}}
            """;
        var (summary, details) = AuditWords.Describe("PhotoEmailSend", AuditAction.Added, changes, currentName: "Maya Santos");
        Assert.Equal("Photo update for the family: Maya Santos", summary);
        Assert.Equal(["3 new photos", "Emailed to 1 guardian"], details);

        (summary, details) = AuditWords.Describe("PhotoEmailSend", AuditAction.Added, """{"EmailCount":{"new":0},"PhotoCount":{"new":1}}""", currentName: null);
        Assert.Equal("Photo update for the family: a child", summary);
        Assert.Equal(["1 new photo", "Not emailed (no guardian email on file, or they turned these emails off): on their page only"], details);
    }

    [Fact]
    public void AnIncidentReport_ReadsAsTheReport_AndACorrectionAsEachPartBeforeAndAfter()
    {
        // Milestone 1.6, task 1. 15:15 UTC is 10:15 AM in Toronto in December.
        var added = """
            {"CentreId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"},"ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000002"},
             "OccurredAtUtc":{"new":"2026-12-07T15:15:00+00:00"},"Location":{"new":"Playground"},"WhatHappened":{"new":"Fell off the slide."},
             "Injury":{"new":null},"FirstAid":{"new":null},"WhoWasTold":{"new":"The director"},"RecordedByName":{"new":"Grace Mensah"},
             "RecordedAtUtc":{"new":"2026-12-07T15:20:00+00:00"},"TabletId":{"new":"aaaaaaaa-0000-4000-8000-000000000003"}}
            """;
        var (summary, details) = AuditWords.Describe("Incident", AuditAction.Added, added, currentName: "Maya Santos");
        Assert.Equal("Incident report logged: Maya Santos", summary);
        Assert.Equal(
            ["Happened: December 7, 2026 at 10:15 AM EST", "Where: Playground", "What happened: Fell off the slide.", "Injury: none",
             "Who at the centre was told: The director"],
            details);

        var corrected = """
            {"Location":{"old":"Playground","new":"Gym"},"Injury":{"old":null,"new":"Bumped knee"},"FirstAid":{"old":null,"new":"Cold pack"},
             "CorrectedAtUtc":{"old":null,"new":"2026-12-07T16:00:00+00:00"},"CorrectedByName":{"old":null,"new":"Dana Director"}}
            """;
        (summary, details) = AuditWords.Describe("Incident", AuditAction.Modified, corrected, currentName: null);
        Assert.Equal("Incident report corrected: a child", summary);
        Assert.Equal(["Where: Playground → Gym", "Injury: none → Bumped knee", "First aid given: none → Cold pack"], details);

        (_, details) = AuditWords.Describe("Incident", AuditAction.Modified,
            """{"OccurredAtUtc":{"old":"2026-12-07T15:15:00+00:00","new":"2026-12-07T15:05:00+00:00"}}""", currentName: "Maya Santos");
        Assert.Equal(["Happened: December 7, 2026 at 10:15 AM EST → December 7, 2026 at 10:05 AM EST"], details);
    }

    [Fact]
    public void AnIncidentReport_SentToTheFamily_Signed_AndKeptAsAPdf()
    {
        // Milestone 1.6, task 2.
        var (summary, details) = AuditWords.Describe("Incident", AuditAction.Modified,
            """{"FamilyEmailedAtUtc":{"old":null,"new":"2026-12-07T15:20:00+00:00"},"FamilyEmailCount":{"old":null,"new":2}}""", currentName: "Maya Santos");
        Assert.Equal("Incident report sent to the family: Maya Santos", summary);
        Assert.Equal(["Emailed to 2 guardians"], details);
        (_, details) = AuditWords.Describe("Incident", AuditAction.Modified,
            """{"FamilyEmailedAtUtc":{"old":null,"new":"2026-12-07T15:20:00+00:00"},"FamilyEmailCount":{"old":null,"new":1}}""", currentName: "Maya Santos");
        Assert.Equal(["Emailed to 1 guardian"], details);
        (_, details) = AuditWords.Describe("Incident", AuditAction.Modified,
            """{"FamilyEmailedAtUtc":{"old":null,"new":"2026-12-07T15:20:00+00:00"},"FamilyEmailCount":{"old":null,"new":0}}""", currentName: "Maya Santos");
        Assert.Equal(["Not emailed (no guardian email on file): on their page only"], details);

        (summary, details) = AuditWords.Describe("Incident", AuditAction.Modified,
            """{"SignedAtUtc":{"old":null,"new":"2026-12-07T22:30:00+00:00"},"SignedByName":{"old":null,"new":"Ana Santos"},"SignedByContactId":{"old":null,"new":"aaaaaaaa-0000-4000-8000-000000000009"}}""",
            currentName: null);
        Assert.Equal("Incident report signed by the family: a child", summary);
        Assert.Equal(["Signed by: Ana Santos"], details);

        (summary, details) = AuditWords.Describe("IncidentPdf", AuditAction.Added,
            """{"IncidentId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"},"Content":{"new":"SHA-256 00ff, 2048 bytes"}}""", currentName: "Maya Santos");
        Assert.Equal("Signed incident report kept as a PDF: Maya Santos", summary);
        Assert.Empty(details);
    }

    [Fact]
    public void AGuardiansEmailSettings_ReadOnOrOff_AndANewContactSaysNothingOfThem()
    {
        // Milestone 1.5, task 3.
        var changed = """{"PhotoEmailsOff":{"old":false,"new":true},"ReportEmailsOff":{"old":true,"new":false}}""";
        var (summary, details) = AuditWords.Describe("Contact", AuditAction.Modified, changed, currentName: "Demo Parent");
        Assert.Equal("Changed contact Demo Parent", summary);
        Assert.Equal(["Photo emails: on → off", "Daily report emails: off → on"], details);

        // And the same for notifications on their phone.
        var phone = """
            {"ReportNotificationsOff":{"old":false,"new":true},"MessageNotificationsOff":{"old":true,"new":false},
             "AnnouncementNotificationsOff":{"old":false,"new":true},"PhotoNotificationsOff":{"old":false,"new":true}}
            """;
        (summary, details) = AuditWords.Describe("Contact", AuditAction.Modified, phone, currentName: "Demo Parent");
        Assert.Equal("Changed contact Demo Parent", summary);
        Assert.Equal(
            ["Daily report notifications: on → off", "Message notifications: off → on", "Announcement notifications: on → off", "Photo notifications: on → off"], details);

        var added = """
            {"FullName":{"new":"Ana Santos"},"Email":{"new":"ana@example.com"},"ReportEmailsOff":{"new":false},"MessageEmailsOff":{"new":false},
             "AnnouncementEmailsOff":{"new":false},"PhotoEmailsOff":{"new":false},"ReportNotificationsOff":{"new":false},
             "MessageNotificationsOff":{"new":false},"AnnouncementNotificationsOff":{"new":false},"PhotoNotificationsOff":{"new":false}}
            """;
        (summary, details) = AuditWords.Describe("Contact", AuditAction.Added, added, currentName: null);
        Assert.Equal("Added contact Ana Santos", summary);
        Assert.Equal(["Email: ana@example.com"], details);
    }

    [Fact]
    public void ABrowserTurnedOnForNotifications_IsNamed_AndItsAddressIsNot()
    {
        var added = """
            {"Name":{"new":"iPhone"},"Address":{"new":"SHA-256 00ff, 180 bytes"},"PublicKey":{"new":"SHA-256 00ff, 65 bytes"},
             "Secret":{"new":"SHA-256 00ff, 16 bytes"},"UserId":{"new":"aaaaaaaa-0000-4000-8000-000000000007"}}
            """;
        Assert.Equal(("Notifications turned on: iPhone", 0), Said(AuditAction.Added, added, "iPhone"));
        Assert.Equal(("Notifications turned off: iPhone", 0), Said(AuditAction.Deleted, """{"Name":{"old":"iPhone"}}""", null));

        // A change keeps no name of its own, so once the browser is off the list nothing says which it was.
        var changed = """{"Secret":{"old":"SHA-256 00ff, 16 bytes","new":"SHA-256 11ff, 16 bytes"}}""";
        Assert.Equal(("Notifications turned on again: iPhone", 0), Said(AuditAction.Modified, changed, "iPhone"));
        Assert.Equal(("Notifications turned on again: Browser", 0), Said(AuditAction.Modified, changed, null));

        static (string, int) Said(AuditAction action, string changes, string? name)
        {
            var (summary, details) = AuditWords.Describe("NotificationDevice", action, changes, name);
            return (summary, details.Count);
        }
    }

    [Fact]
    public void APhotoConsentAnswer_SaysWhoseAndWhichWay_AndWhoAnswered()
    {
        // Milestone 1.4, task 1.
        var given = """{"ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000002"},"GivenBy":{"new":"Ana Santos, on the enrolment form"},"IsGiven":{"new":true}}""";
        var (summary, details) = AuditWords.Describe("PhotoConsent", AuditAction.Added, given, currentName: "Maya Santos");
        Assert.Equal("Photo consent given: Maya Santos", summary);
        Assert.Equal(["Answered by: Ana Santos, on the enrolment form"], details);

        (summary, _) = AuditWords.Describe("PhotoConsent", AuditAction.Added, """{"IsGiven":{"new":false},"GivenBy":{"new":"Ana"}}""", currentName: null);
        Assert.Equal("Photo consent declined: a child", summary);
    }

    [Fact]
    public void APhotoAndItsChildren_AreDescribedWhenAddedAndRemoved()
    {
        // Milestone 1.4, task 2.
        var added = """{"Caption":{"new":"Painting"},"CentreId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"},"TakenAtUtc":{"new":"2026-12-07T15:00:00+00:00"}}""";
        var (summary, details) = AuditWords.Describe("Photo", AuditAction.Added, added, currentName: null);
        Assert.Equal("Photo added", summary);
        Assert.Equal(["Caption: Painting", "Taken: December 7, 2026 at 10:00 AM EST"], details);
        (summary, _) = AuditWords.Describe("Photo", AuditAction.Deleted, """{"Caption":{"old":"Painting"}}""", currentName: null);
        Assert.Equal("Photo removed", summary);

        Assert.Equal("In a photo: Maya Santos", AuditWords.Describe("PhotoTag", AuditAction.Added, "{}", "Maya Santos").Summary);
        Assert.Equal("Taken out of a photo: Maya Santos", AuditWords.Describe("PhotoTag", AuditAction.Deleted, "{}", "Maya Santos").Summary);
    }

    [Fact]
    public void AFamilysLikeAndComment_AreDescribedWithWhoAndWhat()
    {
        // Milestone 1.4, task 4.
        var (summary, details) = AuditWords.Describe("PhotoLike", AuditAction.Added, """{"Name":{"new":"Ana Santos"}}""", "Maya Santos");
        Assert.Equal("Photo liked: Maya Santos", summary);
        Assert.Equal(["By: Ana Santos"], details);
        Assert.Equal("Photo like removed: Maya Santos", AuditWords.Describe("PhotoLike", AuditAction.Deleted, """{"Name":{"old":"Ana Santos"}}""", "Maya Santos").Summary);

        (summary, details) = AuditWords.Describe("PhotoComment", AuditAction.Added, """{"Name":{"new":"Ana Santos"},"Text":{"new":"Love this!"}}""", "Maya Santos");
        Assert.Equal("Photo comment: Maya Santos", summary);
        Assert.Equal(["By: Ana Santos", "Comment: Love this!"], details);
        (summary, details) = AuditWords.Describe("PhotoComment", AuditAction.Deleted, """{"Name":{"old":"Ana Santos"},"Text":{"old":"Love this!"}}""", "Maya Santos");
        Assert.Equal("Photo comment removed: Maya Santos", summary);
        Assert.Equal(["By: Ana Santos", "Comment: Love this!"], details);
    }

    [Fact]
    public void Messages_AreDescribedWithWhichWayWhoAndWhat()
    {
        // Milestone 1.5, task 1.
        var (summary, details) = AuditWords.Describe("Message", AuditAction.Added,
            """{"FromFamily":{"new":true},"SenderName":{"new":"Ana Santos"},"Text":{"new":"Pickup at 4 today."}}""", "Maya Santos");
        Assert.Equal("Message from the family: Maya Santos", summary);
        Assert.Equal(["From: Ana Santos", "Message: Pickup at 4 today."], details);
        Assert.Equal("Message to the family: Maya Santos", AuditWords.Describe("Message", AuditAction.Added,
            """{"FromFamily":{"new":false},"SenderName":{"new":"Grace Mensah"},"Text":{"new":"Thanks!"}}""", "Maya Santos").Summary);
        Assert.Equal("Conversation with the family started: Maya Santos", AuditWords.Describe("MessageThread", AuditAction.Added, "{}", "Maya Santos").Summary);
        Assert.Equal("Family's messages read by the centre: Maya Santos", AuditWords.Describe("MessageThread", AuditAction.Modified,
            """{"CentreReadAtUtc":{"old":null,"new":"2026-12-04T15:00:00+00:00"}}""", "Maya Santos").Summary);
    }

    [Fact]
    public void Announcements_AreDescribedWrittenSentAndCancelled()
    {
        // Milestone 1.5, task 2.
        var (summary, details) = AuditWords.Describe("Announcement", AuditAction.Added,
            """{"Title":{"new":"Closed Monday"},"Text":{"new":"For the holiday."},"SendAtLocal":{"new":"2026-12-07T08:00:00"}}""", "Closed Monday");
        Assert.Equal("Announcement written: Closed Monday", summary);
        Assert.Equal(["To go: Monday, December 7 at 8:00 AM", "Announcement: For the holiday."], details);
        (summary, details) = AuditWords.Describe("Announcement", AuditAction.Modified,
            """{"SentAtUtc":{"old":null,"new":"2026-12-07T13:00:00+00:00"},"EmailCount":{"old":null,"new":"12"}}""", "Closed Monday");
        Assert.Equal("Announcement sent: Closed Monday", summary);
        Assert.Equal(["Emails: 12"], details);
        Assert.Equal("Announcement cancelled: Closed Monday", AuditWords.Describe("Announcement", AuditAction.Modified,
            """{"CancelledAtUtc":{"old":null,"new":"2026-12-06T13:00:00+00:00"},"CancelledByName":{"old":null,"new":"Dana"}}""", "Closed Monday").Summary);
        Assert.Equal("Announcement reached the family of: Maya Santos", AuditWords.Describe("AnnouncementRecipient", AuditAction.Added, "{}", "Maya Santos").Summary);
    }

    [Fact]
    public void ACentresSendTime_IsShownAsALocalTime()
    {
        var changes = """{"ReportSendTime":{"old":null,"new":"17:30:00"}}""";
        var (_, details) = AuditWords.Describe("Centre", AuditAction.Modified, changes, currentName: "Main Street");
        Assert.Equal(["Daily report send time: none → 5:30 PM"], details);
    }

    [Fact]
    public void ASleepCheck_AndARoomsSleepCheckInterval_AreInWords()
    {
        // Milestone 1.6, task 3.
        var check = """
            {"Kind":{"new":"SleepCheck"},"Position":{"new":"Back"},"OccurredAtUtc":{"new":"2026-12-07T18:15:00+00:00"},
             "ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"}}
            """;
        var (summary, details) = AuditWords.Describe("ReportEntry", AuditAction.Added, check, currentName: "Maya Santos");
        Assert.Equal("Daily report: Maya Santos, sleep check", summary);
        Assert.Equal("Entry: Sleep check: on their back.", details[0]);

        (summary, details) = AuditWords.Describe("Room", AuditAction.Modified,
            """{"SleepCheckMinutes":{"old":null,"new":15}}""", currentName: "Infants");
        Assert.Equal("Changed room Infants", summary);
        Assert.Equal(["Sleep checks every (minutes): none → 15"], details);

        (_, details) = AuditWords.Describe("Room", AuditAction.Added,
            """{"AgeGroup":{"new":"Toddler"},"LicensedCapacity":{"new":12},"Name":{"new":"Toddler 2"},"SleepCheckMinutes":{"new":null}}""", currentName: null);
        Assert.Equal(["Age group: toddler", "Licensed capacity: 12"], details);
    }

    [Fact]
    public void AMedicationAuthorization_AndItsEnd_AreInWords()
    {
        // Milestone 1.6, task 4.
        var added = """
            {"Medication":{"new":"Amoxicillin"},"Amount":{"new":"5 mL"},"Times":{"new":"09:00,13:30"},"Instructions":{"new":"With food"},
             "StartsOn":{"new":"2026-12-07"},"EndsOn":{"new":"2026-12-13"},"AuthorizedByName":{"new":"Ana Santos"},
             "AuthorizedByRelationship":{"new":"Mother"},"ChildId":{"new":"aaaaaaaa-0000-4000-8000-000000000001"}}
            """;
        var (summary, details) = AuditWords.Describe("MedicationAuthorization", AuditAction.Added, added, currentName: "Maya Santos|Amoxicillin");
        Assert.Equal("Medication authorized: Maya Santos, Amoxicillin", summary);
        Assert.Equal(
            ["How much and when: 5 mL at 9:00 AM and 1:30 PM", "Dates: December 7 to 13, 2026", "Instructions: With food", "Authorized by: Ana Santos (Mother)"],
            details);

        (summary, details) = AuditWords.Describe("MedicationAuthorization", AuditAction.Modified,
            """{"EndedAtUtc":{"old":null,"new":"2026-12-09T15:00:00+00:00"},"EndedByName":{"old":null,"new":"Dana Director"}}""", "Maya Santos|Amoxicillin");
        Assert.Equal("Medication authorization ended: Maya Santos, Amoxicillin", summary);
        Assert.Equal(["Ended by: Dana Director"], details);

        Assert.Equal("Medication authorization ended: a child", AuditWords.Describe("MedicationAuthorization", AuditAction.Modified,
            """{"EndedAtUtc":{"old":null,"new":"2026-12-09T15:00:00+00:00"}}""", currentName: null).Summary);
    }

    [Fact]
    public void ADose_IsNamedByItsChildAndMedication_WithWhenAndTheNote()
    {
        // Milestone 1.6, task 5.
        var changes = """
            {"AuthorizationId":{"new":"aaaaaaaa-0000-4000-8000-000000000002"},"GivenAtUtc":{"new":"2026-12-07T14:05:00+00:00"},"Note":{"new":"Took it all"},
             "RecordedByName":{"new":"Liam Fraser"}}
            """;
        var (summary, details) = AuditWords.Describe("MedicationDose", AuditAction.Added, changes, currentName: "Maya Santos|Amoxicillin");
        Assert.Equal("Medication given: Maya Santos, Amoxicillin", summary);
        Assert.Equal(["Given: December 7, 2026 at 9:05 AM EST", "Note: Took it all"], details);
        Assert.Equal("Medication given: a child", AuditWords.Describe("MedicationDose", AuditAction.Added, "{}", currentName: null).Summary);
    }
    [Fact]
    public void TheWaitlistsChanges_SayWhatHappenedToTheChild()
    {
        // Milestone 2.5, task 2.
        var (closed, why) = AuditWords.Describe("Inquiry", AuditAction.Modified, """
            {"ClosedAtUtc":{"old":null,"new":"2027-01-10T15:00:00+00:00"},"ClosedByName":{"old":null,"new":"Dana Director"},
             "ClosedReason":{"old":null,"new":"Took a place elsewhere"}}
            """, currentName: "Noah Tremblay");
        Assert.Equal("Taken off the waitlist: Noah Tremblay", closed);
        Assert.Equal(["Why: Took a place elsewhere"], why);

        Assert.Equal("Back on the waitlist: Noah Tremblay", AuditWords.Describe("Inquiry", AuditAction.Modified, """
            {"ClosedAtUtc":{"old":"2027-01-10T15:00:00+00:00","new":null},"ClosedReason":{"old":"Took a place elsewhere","new":null}}
            """, currentName: "Noah Tremblay").Summary);

        var (priority, given) = AuditWords.Describe("Inquiry", AuditAction.Modified, """{"Priority":{"old":"None","new":"Sibling"}}""", currentName: "Noah Tremblay");
        Assert.Equal("Waitlist priority set: Noah Tremblay", priority);
        Assert.Equal(["Priority: Sibling at the centre"], given);
    }

    // Alberta plan, task 6.
    [Fact]
    public void TheKindOfCareAFamilyAskedFor_AndAChangeToIt_AreShownInWords()
    {
        var (received, asked) = AuditWords.Describe("Inquiry", AuditAction.Added, """
            {"ChildFirstName":{"new":"Noah"},"ChildLastName":{"new":"Park"},"ParentName":{"new":"June Park"},"Program":{"new":"OutOfSchoolCare"}}
            """, currentName: null);
        Assert.Equal("Inquiry received: Noah Park", received);
        Assert.Equal(["From: June Park", "Kind of care: Out-of-school care"], asked);

        var (changed, now) = AuditWords.Describe("Inquiry", AuditAction.Modified,
            """{"Program":{"old":"OutOfSchoolCare","new":"DayCare"}}""", currentName: "Noah Park");
        Assert.Equal("Kind of care on the waitlist set: Noah Park", changed);
        Assert.Equal(["Kind of care: Daycare"], now);

        // Ontario's inquiries have no kind of care, and say nothing about it.
        Assert.Equal(["From: Claire Tremblay"], AuditWords.Describe("Inquiry", AuditAction.Added, """
            {"ChildFirstName":{"new":"Noah"},"ChildLastName":{"new":"Tremblay"},"ParentName":{"new":"Claire Tremblay"}}
            """, currentName: null).Details);
    }

    [Fact]
    public void ACentresWaitlistPolicy_IsShownInWords()
    {
        var (summary, details) = AuditWords.Describe("Centre", AuditAction.Modified,
            """{"WaitlistPolicy":{"old":null,"new":"Siblings go first."}}""", currentName: "Eastside");

        Assert.Equal("Changed centre Eastside", summary);
        Assert.Equal(["Waitlist policy: none → Siblings go first."], details);
    }
}
