using Alaga.Ratios;
using Alaga.Shared.Reports;

namespace Alaga.UnitTests;

/// <summary>Milestone 1.6, task 3: when a sleeping child's check is due, which checks were late, and the entry's shape.</summary>
public class SleepChecksTests
{
    private static readonly Guid Maya = Guid.NewGuid();
    private static readonly DateTimeOffset NineThirty = new(2026, 12, 7, 14, 30, 0, TimeSpan.Zero); // 9:30 AM in Toronto

    private static ReportEntryRecord Nap(DateTimeOffset started, DateTimeOffset? ended = null) =>
        new(Guid.NewGuid(), Maya, ReportEntryKind.Nap, ended ?? started, ended ?? started, StartedAtUtc: started, EndedAtUtc: ended);

    private static ReportEntryRecord Check(DateTimeOffset at, SleepPosition? position = null) =>
        new(Guid.NewGuid(), Maya, ReportEntryKind.SleepCheck, at, at, Position: position);

    [Fact]
    public void TheFirstCheck_IsDueAnIntervalAfterTheChildFellAsleep_ThenAnIntervalAfterTheLast()
    {
        var nap = Nap(NineThirty);
        var due = SleepChecks.Due([nap], NineThirty.AddMinutes(10), intervalMinutes: 15)!;
        Assert.Equal((nap, (DateTimeOffset?)null, NineThirty.AddMinutes(15), false), (due.Nap, due.LastCheckUtc, due.DueAtUtc, due.IsLate));

        var check = Check(NineThirty.AddMinutes(14));
        due = SleepChecks.Due([nap, check], NineThirty.AddMinutes(20), 15)!;
        Assert.Equal((check.OccurredAtUtc, NineThirty.AddMinutes(29), false), (due.LastCheckUtc!.Value, due.DueAtUtc, due.IsLate));

        // Exactly on time isn't late; a minute past is.
        Assert.False(SleepChecks.Due([nap, check], NineThirty.AddMinutes(29), 15)!.IsLate);
        Assert.True(SleepChecks.Due([nap, check], NineThirty.AddMinutes(30), 15)!.IsLate);
    }

    [Fact]
    public void NoCheckIsDue_WhenAwake_BeforeTheNap_OrInARoomWithNoInterval()
    {
        Assert.Null(SleepChecks.Due([Nap(NineThirty, NineThirty.AddHours(1))], NineThirty.AddHours(2), 15));
        Assert.Null(SleepChecks.Due([Nap(NineThirty)], NineThirty.AddMinutes(-5), 15));
        Assert.Null(SleepChecks.Due([Nap(NineThirty)], NineThirty.AddMinutes(30), intervalMinutes: null));
        Assert.Null(SleepChecks.Due([], NineThirty, 15));
        // Checks from an earlier nap don't count toward this one.
        var morning = Nap(NineThirty.AddHours(-2), NineThirty.AddHours(-1));
        var due = SleepChecks.Due([morning, Check(NineThirty.AddMinutes(-90)), Nap(NineThirty)], NineThirty.AddMinutes(5), 15)!;
        Assert.Null(due.LastCheckUtc);
        Assert.Equal(NineThirty.AddMinutes(15), due.DueAtUtc);
    }

    [Fact]
    public void ACheckMoreThanAnIntervalAfterTheOneBefore_IsLate_InEachNapOnItsOwn()
    {
        var first = Check(NineThirty.AddMinutes(15));
        var late = Check(NineThirty.AddMinutes(31));
        var onTime = Check(NineThirty.AddMinutes(45));
        var afternoon = Nap(NineThirty.AddHours(4), NineThirty.AddHours(5));
        var lateFirst = Check(NineThirty.AddHours(4).AddMinutes(20));
        IReadOnlyList<ReportEntryRecord> report =
            [Nap(NineThirty, NineThirty.AddHours(1)), first, late, onTime, afternoon, lateFirst];

        Assert.Equal(new HashSet<Guid> { late.Id, lateFirst.Id }, SleepChecks.Late(report, 15));
        Assert.Empty(SleepChecks.Late(report, 30));
        Assert.Empty(SleepChecks.Late(report, null));
    }

    [Fact]
    public void ARoomsInterval_IsFiveTo120Minutes_OrNone()
    {
        Assert.Null(SleepChecks.CheckInterval(null));
        Assert.Null(SleepChecks.CheckInterval(5));
        Assert.Null(SleepChecks.CheckInterval(120));
        Assert.Equal("Sleep checks are every 5 to 120 minutes, or leave it empty for none.", SleepChecks.CheckInterval(4));
        Assert.Equal("Sleep checks are every 5 to 120 minutes, or leave it empty for none.", SleepChecks.CheckInterval(121));
    }

    [Fact]
    public void ASleepCheck_CarriesAPositionOrNothing_IsInWords_AndIsntInTheFamilysReport()
    {
        Assert.Null(ReportEntryRules.Check(Check(NineThirty)));
        Assert.Null(ReportEntryRules.Check(Check(NineThirty, SleepPosition.Back)));
        Assert.Equal("A sleep check entry carries something it doesn't use.", ReportEntryRules.Check(Check(NineThirty) with { Text = "Fine" }));
        Assert.Equal("A nap entry carries something it doesn't use.", ReportEntryRules.Check(Nap(NineThirty) with { Position = SleepPosition.Side }));

        Assert.Equal("Sleep check: on their back.", ReportWords.Describe(Check(NineThirty, SleepPosition.Back), TimeZoneInfo.Utc));
        Assert.Equal("Sleep check: on their front.", ReportWords.Describe(Check(NineThirty, SleepPosition.Front), TimeZoneInfo.Utc));
        Assert.Equal("Sleep check.", ReportWords.Describe(Check(NineThirty), TimeZoneInfo.Utc));
        Assert.Equal("Sleep check", ReportWords.Kind(ReportEntryKind.SleepCheck));

        var nap = Nap(NineThirty, NineThirty.AddHours(1));
        IReadOnlyList<ReportEntryRecord> entries = [nap, Check(NineThirty.AddMinutes(15))];
        Assert.Equal(2, DailyReport.Current(entries).Count);
        Assert.Equal([nap], DailyReport.ForFamily(entries));
    }
}
