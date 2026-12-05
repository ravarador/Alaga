using Alaga.Ratios;
using Alaga.Web.Reports;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.3, task 4: the daily report email, and the scheduled send's wake-up.</summary>
public class ReportSendingTests
{
    private static readonly TimeZoneInfo Ontario = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    [Fact]
    public void TheEmail_ListsTheDayInOrder_InTheCentresTime_WithTheLink()
    {
        var maya = Guid.NewGuid();
        var at = new DateTimeOffset(2026, 12, 7, 17, 10, 0, TimeSpan.Zero); // 12:10 PM in Toronto
        IReadOnlyList<ReportEntryRecord> report =
        [
            new(Guid.NewGuid(), maya, ReportEntryKind.Meal, at, at, Meal: MealKind.Lunch, Eaten: AmountEaten.All, Text: "Pasta"),
            new(Guid.NewGuid(), maya, ReportEntryKind.Nap, at.AddHours(2), at.AddHours(2), StartedAtUtc: at.AddMinutes(30), EndedAtUtc: at.AddHours(2)),
            new(Guid.NewGuid(), maya, ReportEntryKind.SupplyAlert, at.AddHours(3), at.AddHours(3), Supply: Supply.Diapers),
        ];

        var email = ReportSending.Email("ana@family.test", "Maya", "Sunrise Main Street", new DateOnly(2026, 12, 7), report, Ontario,
            "https://alaga.test" + ReportSending.FamilyReportPath(maya, new DateOnly(2026, 12, 7)));

        Assert.Equal("ana@family.test", email.To);
        Assert.Equal("Maya's daily report for Monday, December 7", email.Subject);
        Assert.Equal(
            """
            Here is Maya's day at Sunrise Main Street on Monday, December 7, 2026.

            12:10 PM: Lunch: Pasta. Ate all.
            12:40 PM: Napped 12:40 PM to 2:10 PM (1 h 30 min).
            3:10 PM: Please bring diapers.

            You can also read it in Alaga:
            """.ReplaceLineEndings("\n"),
            email.Body);
        Assert.Equal($"https://alaga.test/app/family/{maya}/reports/2026-12-07", email.Link);

        var noLink = ReportSending.Email("ana@family.test", "Maya", "Sunrise Main Street", new DateOnly(2026, 12, 7), report, Ontario, null);
        Assert.EndsWith("You can also read it in Alaga, under My children.", noLink.Body);
        Assert.Null(noLink.Link);
    }

    [Fact]
    public async Task ANudge_WakesTheScheduledSend_AndTwoNudgesWakeItOnce()
    {
        var schedule = new ReportSendSchedule();
        schedule.Nudge();
        schedule.Nudge();

        await schedule.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(1));
        var second = schedule.WaitAsync(TimeSpan.FromMilliseconds(200), CancellationToken.None);
        Assert.False(second.IsCompleted);
        await second;
    }
}
