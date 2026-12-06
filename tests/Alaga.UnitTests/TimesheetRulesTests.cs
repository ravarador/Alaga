using Alaga.Data.Entities;
using Alaga.Web.Localization;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.4, task 6: hours from the time clock, corrections beside the punches, and the payroll CSV.</summary>
public class TimesheetRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    // Monday, November 30, 2026, in Toronto (EST, UTC-5).
    private static readonly DateOnly Monday = new(2026, 11, 30);

    private static readonly DateTimeOffset Later = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Toronto);

    private static SheetPunch Punch(TimePunchKind kind, DateTimeOffset at, bool added = false, bool voided = false) =>
        new(Guid.NewGuid(), kind, at, added, voided, null);

    private static readonly Dictionary<DateOnly, int> NoShifts = [];

    [Fact]
    public void ADay_IsClockInToClockOut_LessTheBreak_AgainstTheShift()
    {
        SheetPunch[] punches =
        [
            Punch(TimePunchKind.ClockIn, At(Monday, 7, 2)),
            Punch(TimePunchKind.BreakStart, At(Monday, 11, 30)),
            Punch(TimePunchKind.BreakEnd, At(Monday, 12, 0)),
            Punch(TimePunchKind.ClockOut, At(Monday, 15, 5)),
        ];
        var day = Assert.Single(TimesheetRules.Days(punches, new Dictionary<DateOnly, int> { [Monday] = 450 }, Toronto, Later));
        Assert.Equal((Monday, At(Monday, 7, 2), At(Monday, 15, 5), 30, 453, 450, false), (day.Day, day.FirstIn, day.LastOut, day.BreakMinutes, day.WorkedMinutes, day.ScheduledMinutes, day.Corrected));
        Assert.Empty(day.Problems);
        Assert.Equal("7:02 AM", TimesheetRules.Time(day.FirstIn!.Value, Toronto));
        Assert.Equal("7.55", TimesheetRules.DecimalHours(453));
        Assert.Equal("0.00", TimesheetRules.DecimalHours(0));
    }

    [Fact]
    public void AMissedClockOut_IsntCounted_AndIsNamed_UntilACorrectionAddsIt()
    {
        var tuesday = Monday.AddDays(1);
        var clockIn = Punch(TimePunchKind.ClockIn, At(Monday, 7, 0));
        // Monday's clock out was missed; Tuesday is whole. A shift on Wednesday wasn't worked.
        SheetPunch[] punches = [clockIn, Punch(TimePunchKind.ClockIn, At(tuesday, 7, 0)), Punch(TimePunchKind.ClockOut, At(tuesday, 15, 0))];
        var scheduled = new Dictionary<DateOnly, int> { [Monday.AddDays(2)] = 480 };
        var days = TimesheetRules.Days(punches, scheduled, Toronto, Later);
        Assert.Equal([Monday, tuesday, Monday.AddDays(2)], days.Select(d => d.Day));
        Assert.Equal([0, 480, 0], days.Select(d => d.WorkedMinutes));
        Assert.Equal(["Clocked in at 7:00 AM with no clock out: not counted."], days[0].Problems);
        Assert.Equal(480, days[2].ScheduledMinutes);

        // The director adds the clock out: Monday counts, and is marked corrected.
        var fixedDays = TimesheetRules.Days([.. punches, Punch(TimePunchKind.ClockOut, At(Monday, 15, 0), added: true)], scheduled, Toronto, Later);
        Assert.Equal((480, true), (fixedDays[0].WorkedMinutes, fixedDays[0].Corrected));
        Assert.Empty(fixedDays[0].Problems);
        Assert.False(fixedDays[1].Corrected);

        // Someone still in today isn't a missed clock out.
        var today = TimesheetRules.Days([Punch(TimePunchKind.ClockIn, Later.AddHours(-2))], NoShifts, Toronto, Later);
        Assert.Equal(["Still clocked in since 5:00 AM: not counted yet."], today.Single().Problems);
    }

    [Fact]
    public void PunchesOutOfTurn_AreNamed_AndVoidedOnesDontCount()
    {
        SheetPunch[] punches =
        [
            Punch(TimePunchKind.ClockOut, At(Monday, 6, 0)),
            Punch(TimePunchKind.BreakEnd, At(Monday, 6, 30)),
            Punch(TimePunchKind.ClockIn, At(Monday, 7, 0)),
            // A wrong second clock in, voided by the director.
            Punch(TimePunchKind.ClockIn, At(Monday, 8, 0), voided: true),
            Punch(TimePunchKind.BreakStart, At(Monday, 12, 0)),
            Punch(TimePunchKind.ClockOut, At(Monday, 12, 30)),
        ];
        var day = Assert.Single(TimesheetRules.Days(punches, NoShifts, Toronto, Later));
        Assert.Equal(
            [
                "Clocked out at 6:00 AM without clocking in.",
                "Break ended at 6:30 AM without starting one.",
                "Clocked out at 12:30 PM during a break: the break counts until then.",
            ],
            day.Problems);
        Assert.Equal((30, 300), (day.BreakMinutes, day.WorkedMinutes));
    }

    [Fact]
    public void AStretchOverMidnight_CountsOnTheDayItBegan()
    {
        SheetPunch[] punches = [Punch(TimePunchKind.ClockIn, At(Monday, 22, 0)), Punch(TimePunchKind.ClockOut, At(Monday.AddDays(1), 6, 0))];
        var day = Assert.Single(TimesheetRules.Days(punches, NoShifts, Toronto, Later));
        Assert.Equal((Monday, 480), (day.Day, day.WorkedMinutes));
    }

    [Fact]
    public void Corrections_AddPunches_AndVoidThemOrTheTablets()
    {
        var staff = Guid.NewGuid();
        var fromTablet = new PunchRow(Guid.NewGuid(), staff, TimePunchKind.ClockIn, At(Monday, 8, 0));
        var added = Correction(staff, kind: TimePunchKind.ClockIn, at: At(Monday, 7, 0), reason: "Forgot to clock in");
        var voidTablet = Correction(staff, voids: fromTablet.Id, reason: "Clocked in late by mistake");
        var addedOut = Correction(staff, kind: TimePunchKind.ClockOut, at: At(Monday, 15, 0), reason: "Typo");
        var voidAdded = Correction(staff, voids: addedOut.Id, reason: "Wrong time");
        var punches = TimesheetRules.Apply([fromTablet], [added, voidTablet, addedOut, voidAdded]);
        Assert.Equal(
            [
                (TimePunchKind.ClockIn, true, false, "Forgot to clock in"),
                (TimePunchKind.ClockIn, false, true, "Clocked in late by mistake"),
                (TimePunchKind.ClockOut, true, true, "Wrong time"),
            ],
            punches.Select(p => (p.Kind, p.Added, p.Voided, p.Note)));
    }

    [Fact]
    public void APayPeriod_IsUpTo31Days_AndDefaultsToTheTwoWeeksBefore()
    {
        Assert.Equal((new DateOnly(2026, 11, 16), new DateOnly(2026, 11, 29)), TimesheetRules.DefaultPeriod(new DateOnly(2026, 12, 2)));
        Assert.Empty(TimesheetRules.CheckPeriod(Monday, Monday.AddDays(30)));
        Assert.Equal(["Choose a pay period of 31 days or fewer."], TimesheetRules.CheckPeriod(Monday, Monday.AddDays(31)));
        Assert.Equal(["The last day can't be before the first."], TimesheetRules.CheckPeriod(Monday, Monday.AddDays(-1)));
        Assert.Equal(["Choose the first and last day of the pay period."], TimesheetRules.CheckPeriod(null, Monday));
    }

    [Fact]
    public void AnAddedPunch_NeedsWhatWhenAndWhy_AndIsntInTheFuture()
    {
        Assert.Empty(TimesheetRules.CheckAdd(new(TimePunchKind.ClockOut, Monday, new TimeOnly(15, 0), "Forgot"), Toronto, Later));
        Assert.Equal(["Choose what to add.", "Choose the day and time.", "Say why."], TimesheetRules.CheckAdd(new(null, null, null, " "), Toronto, Later));
        Assert.Equal(["A punch can't be in the future."], TimesheetRules.CheckAdd(new(TimePunchKind.ClockIn, new DateOnly(2026, 12, 10), new TimeOnly(8, 0), "x"), Toronto, Later));
        Assert.Equal(["Keep the reason to 500 characters."], TimesheetRules.CheckAdd(new(TimePunchKind.ClockIn, Monday, new TimeOnly(8, 0), new string('x', 501)), Toronto, Later));
    }

    [Fact]
    public void LocalTimes_BecomeUtc_AcrossTheClockChanges()
    {
        // EST (UTC-5) and EDT (UTC-4).
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero), TimesheetRules.UtcOf(Monday, new TimeOnly(7, 0), Toronto));
        Assert.Equal(new DateTimeOffset(2026, 7, 6, 11, 0, 0, TimeSpan.Zero), TimesheetRules.UtcOf(new DateOnly(2026, 7, 6), new TimeOnly(7, 0), Toronto));
        // March 8, 2026: 2:30 AM doesn't happen, so it's read as 3:30 AM EDT. November 1, 2026: 1:30 AM happens twice; the first is EDT.
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), TimesheetRules.UtcOf(new DateOnly(2026, 3, 8), new TimeOnly(2, 30), Toronto));
        Assert.Equal(new DateTimeOffset(2026, 11, 1, 5, 30, 0, TimeSpan.Zero), TimesheetRules.UtcOf(new DateOnly(2026, 11, 1), new TimeOnly(1, 30), Toronto));
    }

    [Fact]
    public void TheCsv_HasARowPerPersonAndDay_InThePeriod_WithSafeCells()
    {
        var day = new TimesheetDay(Monday, At(Monday, 7, 2), At(Monday, 15, 5), 30, 453, 450, true, ["Clocked out at 3:05 PM during a break, then left."]);
        var before = day with { Day = Monday.AddDays(-1) };
        var sheet = new Timesheet(Guid.NewGuid(), "Sunrise – Main Street", "America/Toronto", Monday, Monday.AddDays(13), Monday.AddDays(20),
            [
                new TimesheetStaff(Guid.NewGuid(), "Grace Mensah", [before, day], []),
                new TimesheetStaff(Guid.NewGuid(), "=HYPERLINK(\"x\")", [day with { Corrected = false, Problems = [] }], []),
            ]);
        Assert.Equal(
            "Staff member,Day,Scheduled hours,Hours worked,First clock in,Last clock out,Unpaid break (minutes),Corrected,Notes\r\n"
            + "Grace Mensah,2026-11-30,7.50,7.55,7:02 AM,3:05 PM,30,Yes,\"Clocked out at 3:05 PM during a break, then left.\"\r\n"
            + "\"'=HYPERLINK(\"\"x\"\")\",2026-11-30,7.50,7.55,7:02 AM,3:05 PM,30,No,\r\n",
            TimesheetRules.Csv(sheet));
        Assert.Equal("timesheets-sunrise-main-street-2026-11-30-to-2026-12-13.csv", TimesheetRules.FileName(sheet));
    }

    [Fact]
    public void InFrench_TheScreenReadsFrench_ButTheCsvKeepsItsColumnsDaysAndTimes()
    {
        // Milestone 4.4, task 5c: payroll software reads every file the same way; the notes follow the reader.
        SheetPunch[] punches = [Punch(TimePunchKind.ClockIn, At(Monday, 7, 2))];
        var (time, day) = Languages.In(Languages.French, () =>
            (TimesheetRules.Time(At(Monday, 7, 2), Toronto), Assert.Single(TimesheetRules.Days(punches, NoShifts, Toronto, Later))));
        Assert.Equal("7 h 02", time);
        Assert.Equal(["Arrivée pointée à 7 h 02 sans pointage de départ : non comptée."], day.Problems);

        var sheet = new Timesheet(Guid.NewGuid(), "Sunrise", "America/Toronto", Monday, Monday, Monday.AddDays(7),
            [new TimesheetStaff(Guid.NewGuid(), "Grace Mensah", [new TimesheetDay(Monday, At(Monday, 7, 2), At(Monday, 15, 5), 30, 453, 450, true, [])], [])]);
        Assert.Equal(
            "Staff member,Day,Scheduled hours,Hours worked,First clock in,Last clock out,Unpaid break (minutes),Corrected,Notes\r\n"
            + "Grace Mensah,2026-11-30,7.50,7.55,7:02 AM,3:05 PM,30,Yes,\r\n",
            Languages.In(Languages.French, () => TimesheetRules.Csv(sheet)));
    }

    private static TimePunchCorrection Correction(Guid staff, Guid? voids = null, TimePunchKind? kind = null, DateTimeOffset? at = null, string reason = "x") => new()
    {
        Id = Guid.NewGuid(), StaffMemberId = staff, VoidsPunchId = voids, Kind = kind, AtUtc = at, Reason = reason, CorrectedByName = "Dana",
    };
}
