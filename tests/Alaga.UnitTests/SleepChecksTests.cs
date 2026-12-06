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
    [Fact]
    public void AGap_IsAnyStretchOfANapLongerThanTheInterval_FromFallingAsleepOrACheck_ToTheNextCheckOrWaking()
    {
        // 9:30 to 10:30: checks at 9:45, 10:05 (20 minutes after the one before) and 10:15; woke at 10:30, 15 minutes after the last.
        var morning = Nap(NineThirty, NineThirty.AddHours(1));
        IReadOnlyList<ReportEntryRecord> report =
            [morning, Check(NineThirty.AddMinutes(15)), Check(NineThirty.AddMinutes(35)), Check(NineThirty.AddMinutes(45))];
        var gap = Assert.Single(SleepChecks.Gaps(report, 15, NineThirty.AddHours(3)));
        Assert.Equal((morning, NineThirty.AddMinutes(15), (DateTimeOffset?)NineThirty.AddMinutes(35)), (gap.Nap, gap.FromUtc, gap.ToUtc));
        Assert.Equal(TimeSpan.FromMinutes(20), gap.Length(NineThirty.AddHours(3)));
        // Exactly the interval isn't a gap.
        Assert.Empty(SleepChecks.Gaps(report, 20, NineThirty.AddHours(3)));

        // No check at all in a nap longer than the interval: one gap, asleep to awake.
        var noChecks = Nap(NineThirty, NineThirty.AddMinutes(40));
        gap = Assert.Single(SleepChecks.Gaps([noChecks], 15, NineThirty.AddHours(3)));
        Assert.Equal((NineThirty, (DateTimeOffset?)NineThirty.AddMinutes(40)), (gap.FromUtc, gap.ToUtc));

        // Too long from the last check to waking.
        gap = Assert.Single(SleepChecks.Gaps([Nap(NineThirty, NineThirty.AddMinutes(50)), Check(NineThirty.AddMinutes(10))], 15, NineThirty.AddHours(3)));
        Assert.Equal((NineThirty.AddMinutes(10), (DateTimeOffset?)NineThirty.AddMinutes(50)), (gap.FromUtc, gap.ToUtc));
    }

    [Fact]
    public void ANapNotEnded_IsOpenToNow_AndChecksElsewhereDontCount()
    {
        var nap = Nap(NineThirty);
        var check = Check(NineThirty.AddMinutes(10));
        // Not yet past the interval since the last check: no gap.
        Assert.Empty(SleepChecks.Gaps([nap, check], 15, NineThirty.AddMinutes(25)));
        var gap = Assert.Single(SleepChecks.Gaps([nap, check], 15, NineThirty.AddMinutes(40)));
        Assert.Equal((NineThirty.AddMinutes(10), (DateTimeOffset?)null), (gap.FromUtc, gap.ToUtc));
        Assert.Equal(TimeSpan.FromMinutes(30), gap.Length(NineThirty.AddMinutes(40)));

        // A check before the nap, or a nap starting after now, counts for nothing; no interval means no gaps.
        Assert.Single(SleepChecks.Gaps([Check(NineThirty.AddMinutes(-5)), Nap(NineThirty, NineThirty.AddMinutes(20))], 15, NineThirty.AddHours(1)));
        Assert.Empty(SleepChecks.Gaps([Nap(NineThirty.AddHours(2))], 15, NineThirty));
        Assert.Empty(SleepChecks.Gaps([Nap(NineThirty, NineThirty.AddHours(2))], null, NineThirty.AddHours(3)));
    }
}
