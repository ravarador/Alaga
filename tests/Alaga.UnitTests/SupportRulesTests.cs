using Alaga.Data.Entities;
using Alaga.Web.Auditing;
using Alaga.Web.Localization;
using Alaga.Web.Support;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.5, task 1: the rules of a support session, and how the centre is told about it in
/// the email, the audit log and their language.
/// </summary>
public class SupportRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static SupportSession Session() => new()
    {
        Id = Guid.NewGuid(),
        OrganisationId = Guid.NewGuid(),
        CentreId = Guid.NewGuid(),
        SupportUserId = Guid.NewGuid(),
        SupportName = "Sam Lee",
        Reason = "The director asked for help with a menu upload.",
        OpenedAtUtc = new DateTimeOffset(2026, 12, 7, 19, 0, 0, TimeSpan.Zero),
        EndsAtUtc = new DateTimeOffset(2026, 12, 7, 20, 0, 0, TimeSpan.Zero),
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   help   ")]
    [InlineData("123456789")]
    public void AReasonThatSaysNothing_IsRefused(string? reason)
    {
        Assert.Equal("Write why you're opening the session, so the centre knows: at least 10 characters.",
            Languages.In(Languages.English, () => SupportRules.CheckReason(reason)));
        Assert.Equal("Écrivez pourquoi vous ouvrez la session, pour que le centre le sache : au moins 10 caractères.",
            Languages.In(Languages.French, () => SupportRules.CheckReason(reason)));
    }

    [Fact]
    public void AReason_IsBetween10And1000Characters()
    {
        Assert.Null(SupportRules.CheckReason("1234567890"));
        Assert.Null(SupportRules.CheckReason(new string('a', SupportSession.MaxReasonLength)));
        Assert.Equal("The reason can be at most 1000 characters.",
            Languages.In(Languages.English, () => SupportRules.CheckReason(new string('a', SupportSession.MaxReasonLength + 1))));
    }

    [Fact]
    public void ASession_IsOpenUntilItEndsOrRunsOut()
    {
        var session = Session();
        Assert.Equal(TimeSpan.FromHours(1), SupportRules.SessionLength);
        Assert.True(session.IsOpenAt(session.OpenedAtUtc));
        Assert.True(session.IsOpenAt(session.EndsAtUtc.AddSeconds(-1)));
        Assert.False(session.IsOpenAt(session.EndsAtUtc));

        session.EndedAtUtc = session.OpenedAtUtc.AddMinutes(10);
        session.EndedByName = "Sam Lee";
        Assert.False(session.IsOpenAt(session.OpenedAtUtc.AddMinutes(11)));
    }

    [Fact]
    public void ChangesMadeInASession_AreLoggedUnderTheSupportPersonsName()
    {
        Assert.Equal("Sam Lee (Alaga support)", SupportRules.ActorName("Sam Lee"));
        var longName = SupportRules.ActorName(new string('x', 300));
        Assert.Equal(SupportSession.MaxNameLength, longName.Length);
        Assert.EndsWith(" (Alaga support)", longName);

        // Read in the audit log, in the reader's language; other names stay as they were.
        Assert.Equal("Sam Lee (soutien Alaga)", Languages.In(Languages.French, () => AuditWords.Who("Sam Lee (Alaga support)")));
        Assert.Equal("Sam Lee (Alaga support)", Languages.In(Languages.English, () => AuditWords.Who("Sam Lee (Alaga support)")));
        Assert.Equal("Maria Santos", Languages.In(Languages.French, () => AuditWords.Who("Maria Santos")));
    }

    [Fact]
    public void TheCentresManagers_AreEmailedWhoWhyAndUntilWhen()
    {
        var session = Session();
        var english = Languages.In(Languages.English, () => SupportService.Email("owner@example.ca", session, "Main Street", Toronto, "https://alaga.example/app/audit"));
        Assert.Equal("owner@example.ca", english.To);
        Assert.Equal("Alaga support opened a session at Main Street", english.Subject);
        Assert.Equal(
            "Sam Lee from Alaga support opened a session at Main Street on December 7, 2026 at 2:00 PM EST, for this reason: \"The director asked for help with a menu upload.\"\n\n" +
            "Until it ends, at December 7, 2026 at 3:00 PM EST at the latest, they can see and change Main Street's records as its director can. Everything they change is in your audit log under their name.\n\n" +
            "If you didn't expect this session, contact Alaga support.",
            english.Body);
        Assert.Equal("https://alaga.example/app/audit", english.Link);

        var french = Languages.In(Languages.French, () => SupportService.Email("owner@example.ca", session, "Main Street", Toronto, null));
        Assert.Equal("Le soutien Alaga a ouvert une session à Main Street", french.Subject);
        Assert.StartsWith(
            "Sam Lee, du soutien Alaga, a ouvert une session à Main Street le 7 décembre 2026 à 14 h 00 HNE, pour cette raison : « The director asked for help with a menu upload. »",
            french.Body);
        Assert.Contains("au plus tard le 7 décembre 2026 à 15 h 00 HNE", french.Body);
    }

    [Fact]
    public void TheAuditLog_ShowsTheOpeningWithItsReason_AndTheEnd()
    {
        const string opened = """
            {"CentreId":{"new":"0a1a6a00-0000-4000-8000-000000000002"},"SupportName":{"new":"Sam Lee"},"Reason":{"new":"Menu upload help."},"EndedAtUtc":{"new":null}}
            """;
        var (summary, details) = Languages.In(Languages.English, () => AuditWords.Describe("SupportSession", AuditAction.Added, opened, currentName: null));
        Assert.Equal("Support session opened by Sam Lee", summary);
        Assert.Equal(["Reason: Menu upload help."], details);
        Assert.Equal("Session de soutien ouverte par Sam Lee",
            Languages.In(Languages.French, () => AuditWords.Describe("SupportSession", AuditAction.Added, opened, currentName: null).Summary));
        Assert.Equal("Support session ended", Languages.In(Languages.English, () => AuditWords.Describe(
            "SupportSession", AuditAction.Modified, """{"EndedAtUtc":{"old":null,"new":"2026-12-07T19:10:00+00:00"}}""", currentName: null).Summary));
    }
}
