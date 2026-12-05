using Alaga.Ratios;
using Alaga.Web.Reports;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.3, task 5: the supply alert email, and the send's wake-up.</summary>
public class SupplyAlertSendingTests
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly DateTimeOffset At = new(2026, 12, 7, 20, 5, 0, TimeSpan.Zero); // 3:05 PM in Toronto

    [Fact]
    public void TheEmail_SaysWhatToBring_AndWhen_InTheCentresTime_WithTheLink()
    {
        var maya = Guid.NewGuid();
        var alert = new ReportEntryRecord(Guid.NewGuid(), maya, ReportEntryKind.SupplyAlert, At, At, Supply: Supply.Diapers, Text: "Size 4, please.");

        var email = SupplyAlertSending.Email("ana@family.test", "Maya", "Sunrise Main Street", alert, isUpdate: false, Ontario,
            "https://alaga.test" + SupplyAlertSending.FamilyChildPath(maya));

        Assert.Equal("ana@family.test", email.To);
        Assert.Equal("Supply alert for Maya", email.Subject);
        Assert.Equal(
            """
            Sunrise Main Street asks you to bring something for Maya:

            Please bring diapers. Size 4, please.

            Sent at 3:05 PM on Monday, December 7.
            You can also see it in Alaga:
            """.ReplaceLineEndings("\n"),
            email.Body);
        Assert.Equal($"https://alaga.test/app/family/{maya}", email.Link);
    }

    [Fact]
    public void ACorrection_IsSentAsAChange_AndWithoutALinkSaysWhereToLook()
    {
        var alert = new ReportEntryRecord(
            Guid.NewGuid(), Guid.NewGuid(), ReportEntryKind.SupplyAlert, At, At, ReplacesEntryId: Guid.NewGuid(), Supply: Supply.Other, Text: "sunscreen");

        var email = SupplyAlertSending.Email("ana@family.test", "Maya", "Sunrise Main Street", alert, isUpdate: true, Ontario, link: null);

        Assert.Equal("Changed supply alert for Maya", email.Subject);
        Assert.StartsWith("Sunrise Main Street changed a supply alert for Maya. It now says:\n\nPlease bring sunscreen.\n", email.Body);
        Assert.EndsWith("You can also see it in Alaga, under My children.", email.Body);
        Assert.Null(email.Link);
    }

    [Fact]
    public async Task ANudge_WakesTheSend_AndDoesntWakeTheScheduledReportSend()
    {
        var alerts = new SupplyAlertWake();
        var reports = new ReportSendSchedule();
        alerts.Nudge();

        await alerts.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1));
        var report = reports.WaitAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None);
        Assert.False(report.IsCompleted);
        await report;
    }
}
