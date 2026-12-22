using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Dashboard;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 4.3, task 2: a centre's ratios over a period, replayed from attendance every 15
/// minutes and checked by the ratio guard, as the organisation dashboard shows them.
/// </summary>
public class RatioHistoryTests
{
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly DateOnly Day = new(2026, 11, 18);
    private static readonly HistoryRoom BusyBees = new(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15, null);
    private static readonly Guid Grace = Guid.NewGuid();
    private static readonly Guid Liam = Guid.NewGuid();
    private static readonly Guid[] Toddlers = [.. Enumerable.Range(0, 6).Select(_ => Guid.NewGuid())];

    private static DateTimeOffset At(int hour, int minute) =>
        new(TimeZoneInfo.ConvertTimeToUtc(Day.ToDateTime(new TimeOnly(hour, minute)), Toronto), TimeSpan.Zero);

    private static AttendanceRecord Event(AttendanceKind kind, DateTimeOffset at, Guid? child = null, Guid? staff = null) =>
        new(Guid.NewGuid(), kind, at, at, child, staff, kind is AttendanceKind.ChildCheckedOut or AttendanceKind.StaffSignedOut ? null : BusyBees.Id);

    /// <summary>
    /// 11:00 Grace and five toddlers (1 to 5, Ontario's toddler ratio); 12:00 a sixth toddler,
    /// over; 12:40 Liam signs in; 1:00 PM everyone leaves.
    /// </summary>
    private static List<AttendanceRecord> Events()
    {
        var events = new List<AttendanceRecord> { Event(AttendanceKind.StaffSignedIn, At(11, 0), staff: Grace) };
        events.AddRange(Toddlers[..5].Select(t => Event(AttendanceKind.ChildCheckedIn, At(11, 0), child: t)));
        events.Add(Event(AttendanceKind.ChildCheckedIn, At(12, 0), child: Toddlers[5]));
        events.Add(Event(AttendanceKind.StaffSignedIn, At(12, 40), staff: Liam));
        events.AddRange(Toddlers.Select(t => Event(AttendanceKind.ChildCheckedOut, At(13, 0), child: t)));
        events.Add(Event(AttendanceKind.StaffSignedOut, At(13, 0), staff: Grace));
        events.Add(Event(AttendanceKind.StaffSignedOut, At(13, 0), staff: Liam));
        return events;
    }

    private static RatioCompliance Check(DateTimeOffset now, IReadOnlyList<AttendanceRecord>? events = null)
    {
        var list = events ?? Events();
        return RatioHistory.Check(
            [Day.AddDays(-1), Day], d => d == Day ? list : [], [BusyBees],
            Toddlers.ToDictionary(t => t, _ => new DateOnly(2024, 11, 1)),
            new Dictionary<Guid, HistoryAdult>
            {
                [Grace] = new("Grace Mensah", AdultKind.Employee, true),
                [Liam] = new("Liam Fraser", AdultKind.Employee, false),
            },
            new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), Toronto, Ontario, now);
    }

    [Fact]
    public void EachQuarterHourWithChildren_IsChecked_AndTheOnesOverAreCounted()
    {
        // 11:00 to 12:45 is 8 quarter hours with children; 12:00, 12:15 and 12:30 have six toddlers and one adult.
        var compliance = Check(At(23, 0));

        Assert.Equal(new RatioCompliance(8, 3), compliance);
        Assert.Equal(62, compliance.PercentInRatio);
        Assert.Equal("62% in ratio: over at 3 of 8 quarter hours", compliance.Text);
    }

    [Fact]
    public void InAlberta_TheNapsLogged_SayWhenTheRestRatioApplied()
    {
        // Alberta plan, task 4. Twelve two-year-olds with Grace alone from 12:00: 1:6 awake, 1:12 at
        // rest. The room has no rest period, so only the naps lower the ratio: everyone is asleep by
        // 12:20, and one child is up at 12:45.
        var alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);
        var poplar = new HistoryRoom(BusyBees.Id, "Poplar", AgeGroup.DayCare19MonthsTo2Years, 12, null);
        var children = Enumerable.Range(0, 12).Select(_ => Guid.NewGuid()).ToList();
        var events = new List<AttendanceRecord> { Event(AttendanceKind.StaffSignedIn, At(12, 0), staff: Grace) };
        events.AddRange(children.Select(c => Event(AttendanceKind.ChildCheckedIn, At(12, 0), child: c)));
        events.AddRange(children.Select(c => Event(AttendanceKind.ChildCheckedOut, At(13, 0), child: c)));
        var naps = children.Select((c, i) => new ReportEntryRecord(
            Guid.NewGuid(), c, ReportEntryKind.Nap, At(12, 20), At(12, 20), StartedAtUtc: At(12, 20), EndedAtUtc: i == 0 ? At(12, 45) : null)).ToList();

        Assert.Equal(new RatioCompliance(4, 3), History(naps, poplar)); // Over at 12:00, 12:15 and 12:45.
        Assert.Equal(new RatioCompliance(4, 4), History([], poplar));
        // A rest period from 12:15 covers the quarter hours a nap doesn't, until a child gets up in it.
        var resting = poplar with { RestPeriod = new RestPeriod(new TimeOnly(12, 15), 60) };
        Assert.Equal(new RatioCompliance(4, 2), History(naps, resting)); // 12:00 and 12:45.
        Assert.Equal(new RatioCompliance(4, 1), History([], resting));

        RatioCompliance History(IEnumerable<ReportEntryRecord> logged, HistoryRoom room) => RatioHistory.Check(
            [Day], _ => events, [room], children.ToDictionary(c => c, _ => Day.AddMonths(-28)),
            new Dictionary<Guid, HistoryAdult> { [Grace] = new("Grace Mensah", AdultKind.Employee, true) },
            new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), Toronto, alberta, At(23, 0), logged.ToLookup(n => n.ChildId));
    }

    [Fact]
    public void TimesStillToCome_AreNotChecked()
    {
        Assert.Equal(new RatioCompliance(5, 1), Check(At(12, 10)));
    }

    [Fact]
    public void ADayInRatio_AndADayWithNoChildren_SaySo()
    {
        var inRatio = Events().Where(e => e.ChildId != Toddlers[5]).ToList();

        Assert.Equal("In ratio at all 8 quarter hours", Check(At(23, 0), inRatio).Text);
        Assert.Equal("No children checked in yet", Check(At(23, 0), []).Text);
    }

    [Fact]
    public void AnUndoneCheckIn_DoesntCount()
    {
        var events = Events();
        var sixth = events.Single(e => e.ChildId == Toddlers[5] && e.Kind == AttendanceKind.ChildCheckedIn);
        events.Add(new AttendanceRecord(Guid.NewGuid(), AttendanceKind.Undone, At(12, 5), At(12, 5), UndoesEventId: sixth.Id));

        Assert.Equal(new RatioCompliance(8, 0), Check(At(23, 0), events));
    }

    [Fact]
    public void Steps_RunEveryQuarterHour_FromOpeningUntilBeforeClosing()
    {
        Assert.Equal([new TimeOnly(8, 0), new TimeOnly(8, 15), new TimeOnly(8, 30), new TimeOnly(8, 45)], RatioHistory.Steps(new TimeOnly(8, 0), new TimeOnly(9, 0)));
    }
}
