using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Auditing;
using Alaga.Web.Children;
using Alaga.Web.Claims;
using Alaga.Web.Localization;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Alberta plan, task 11: what goes on the monthly claim, from the check-ins and the time clock.</summary>
public class MonthlyClaimRulesTests
{
    private static readonly TimeZoneInfo Calgary = CentreTime.Zone("America/Edmonton");

    private static readonly DateOnly November = new(2026, 11, 1);

    // A Monday. Wednesday the 11th is Remembrance Day.
    private static readonly DateOnly Nov2 = new(2026, 11, 2);

    private static readonly DateOnly Dec10 = new(2026, 12, 10);

    private static readonly DateTimeOffset Later = At(Dec10, 12);

    private static readonly Guid Child = Guid.NewGuid();

    private static readonly Guid Educator = Guid.NewGuid();

    private static readonly Guid Foxes = Guid.NewGuid();

    private static readonly Guid Owls = Guid.NewGuid();

    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) => TimesheetRules.UtcOf(day, new TimeOnly(hour, minute), Calgary);

    private static AttendanceRecord ChildEvent(AttendanceKind kind, DateOnly day, int hour, int minute = 0, Guid? room = null, Guid? undoes = null) =>
        new(Guid.NewGuid(), kind, At(day, hour, minute), At(day, hour, minute), kind == AttendanceKind.Undone ? null : Child, null, room, undoes);

    private static AttendanceRecord StaffEvent(AttendanceKind kind, DateOnly day, int hour, int minute = 0, Guid? room = null) =>
        new(Guid.NewGuid(), kind, At(day, hour, minute), At(day, hour, minute), null, Educator, room);

    private static ClaimAttendance Read(IEnumerable<AttendanceRecord> events, bool overnight = false, DateTimeOffset? now = null) =>
        ClaimAttendance.Read(events, Calgary, overnight, now ?? Later);

    // The dates.

    [Fact]
    public void NovembersClaim_OpensOnDecember1_KeepsTheAdvanceUntilThe20th_AndEndsAfter60Days()
    {
        Assert.Equal(new DateOnly(2026, 12, 1), ClaimCalendar.OpensOn(November));
        Assert.Equal(new DateOnly(2026, 12, 20), ClaimCalendar.AdvanceDay(November));
        Assert.Equal(new DateOnly(2027, 1, 29), ClaimCalendar.LastDayToSend(November));
        Assert.Equal(new DateOnly(2027, 2, 28), ClaimCalendar.GuideLastDay(November));
        // The guide's own example.
        Assert.Equal(new DateOnly(2026, 7, 31), ClaimCalendar.GuideLastDay(new DateOnly(2026, 4, 1)));
        // An adjustment: three months after the month it was sent in.
        Assert.Equal(new DateOnly(2027, 3, 31), ClaimCalendar.AdjustBy(new DateOnly(2026, 12, 4)));
        Assert.Equal(November, ClaimCalendar.DefaultMonth(Dec10));
        Assert.Equal(new DateOnly(2026, 12, 1), ClaimCalendar.DefaultMonth(new DateOnly(2027, 1, 3)));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2025, 12, 1), 13), (ClaimCalendar.Months(Dec10)[0], ClaimCalendar.Months(Dec10)[^1], ClaimCalendar.Months(Dec10).Count));
    }

    [Theory]
    [InlineData("2026-11-30", "November 2026 isn't over yet, so these hours will still change. You can send the claim from December 1, 2026.")]
    [InlineData("2026-12-01", "Send it by December 20, 2026 to keep the monthly advance.")]
    [InlineData("2026-12-20", "Send it by December 20, 2026 to keep the monthly advance.")]
    [InlineData("2026-12-21", "The last day to send it is January 29, 2027.")]
    [InlineData("2027-01-29", "The last day to send it is January 29, 2027.")]
    [InlineData("2027-01-30", "The 60 days to send it ended on January 29, 2027. The province's funding guide allows until February 28, 2027: phone the Child Care Claims Unit at 1-855-638-6121.")]
    [InlineData("2027-03-01", "The time to send it ended on February 28, 2027.")]
    public void WhatIsLeftToDo_FollowsTheDay(string today, string expected) =>
        Assert.Equal(expected, ClaimCalendar.Due(November, DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void RemindersCover_TheMonthsThatCanStillBeSent_AndNoOlder()
    {
        Assert.Equal([new(2026, 9, 1), new(2026, 10, 1), November], ClaimCalendar.ToRemindOf(Dec10));
        Assert.Equal([new(2026, 10, 1), November, new(2026, 12, 1)], ClaimCalendar.ToRemindOf(new DateOnly(2027, 1, 1)));
    }

    // A child's hours.

    [Fact]
    public void ACheckInIsPairedWithTheCheckOutAfterIt_AndAMoveBetweenRoomsChangesNothing()
    {
        var attendance = Read(
        [
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2, 7, 15, Owls),
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2, 8, 30),
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2, 15, 20, Foxes),
            ChildEvent(AttendanceKind.ChildMoved, Nov2, 16, 30, Owls),
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2, 17, 0),
            // The other tablet sent a check-out too.
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2, 17, 1),
            ChildEvent(AttendanceKind.ChildAbsent, Nov2.AddDays(1), 9),
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2.AddDays(2), 8, 0, Foxes),
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2.AddDays(2), 16, 0),
        ]);
        Assert.Equal([75, 100, 480], attendance.Stays.Select(s => s.Minutes));
        Assert.Equal([(Child, Nov2.AddDays(1))], attendance.Absences);
        Assert.Equal(Foxes, attendance.MainRooms[Child]);
        Assert.True(attendance.DaysWithChildren(Calgary).SetEquals([Nov2, Nov2.AddDays(2)]));
    }

    [Fact]
    public void AMissingTime_IsNamed_AndNeverGuessed()
    {
        var undone = ChildEvent(AttendanceKind.ChildCheckedOut, Nov2, 9);
        var attendance = Read(
        [
            // Monday: checked out by mistake, undone, and then nobody checked them out.
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2, 8, 0, Foxes),
            undone,
            ChildEvent(AttendanceKind.Undone, Nov2, 9, 5, undoes: undone.Id),
            // Tuesday: whole.
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2.AddDays(1), 8, 0, Foxes),
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2.AddDays(1), 16, 0),
            // Wednesday: only a check-out.
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2.AddDays(2), 16, 10),
        ]);
        var line = Line(Facts(), attendance);
        Assert.Equal([0, 480, 0], line.Days.Select(d => d.Minutes));
        Assert.Equal(["In at 8:00 AM", "8:00 AM to 4:00 PM", "Out at 4:10 PM"], line.Days.Select(d => d.Times));
        Assert.Equal(["Never checked out, so not counted", null, "Checked out without a check-in, so not counted"], line.Days.Select(d => d.Notes.SingleOrDefault()?.Text));
        Assert.Equal((480, 1), (line.AttendedMinutes, line.DaysAttended));
    }

    [Fact]
    public void AChildStillHereToday_IsNotAMistake()
    {
        var line = Line(Facts(), Read([ChildEvent(AttendanceKind.ChildCheckedIn, Nov2, 8, 0, Foxes)], now: At(Nov2, 11)), today: Nov2);
        Assert.Equal(("Still here, so not counted yet", false), (line.Days[0].Notes[0].Text, line.Days[0].Notes[0].ToCheck));
    }

    [Fact]
    public void AnOvernightStay_InA24HourCentre_CountsOnTheDayItBegan_AndASecondCheckInStartsANewOne()
    {
        AttendanceRecord[] events =
        [
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2, 20, 0, Foxes),
            ChildEvent(AttendanceKind.ChildMoved, Nov2.AddDays(1), 1, 0, Owls),
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2.AddDays(1), 6, 30),
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2.AddDays(1), 20, 0, Foxes),
            ChildEvent(AttendanceKind.ChildCheckedIn, Nov2.AddDays(2), 20, 0, Foxes),
            ChildEvent(AttendanceKind.ChildCheckedOut, Nov2.AddDays(3), 6, 0),
        ];
        Assert.Equal([(Nov2, 630), (Nov2.AddDays(1), 0), (Nov2.AddDays(2), 600)], Read(events, overnight: true).Stays.OrderBy(s => s.Day).Select(s => (s.Day, s.Minutes)));
        // A centre that closes at night has no such stay: each half misses its other time.
        Assert.All(Read(events.Where(e => e.Kind != AttendanceKind.ChildMoved)).Stays, s => Assert.Equal(0, s.Minutes));
    }

    // Whether the registration fits.

    [Theory]
    [InlineData(5999, RegistrationBand.From50To99)]
    [InlineData(6000, RegistrationBand.From100)]
    [InlineData(3000, RegistrationBand.From50To99)]
    [InlineData(2999, RegistrationBand.Under50)]
    public void TheBands_StartAt50And100Hours(int minutes, RegistrationBand expected) => Assert.Equal(expected, ClaimChildren.BandOf(minutes));

    [Fact]
    public void UsualHours_AddUpTheUsualWeek_WithoutGeneralHolidays()
    {
        // November 2026 has 21 weekdays; one is Remembrance Day.
        var week = Week(new(8, 0), new(16, 0));
        Assert.Equal(20 * 480, UsualMinutes(week));
        Assert.Equal(21 * 480, ClaimChildren.UsualMinutes([week], November, November.AddDays(29), CentreCalendar.Empty));
        Assert.Null(UsualMinutes());
        // A week recorded later stands for the days before it too, as nothing older is on file.
        Assert.Equal(20 * 480, UsualMinutes(week with { StartsOn = new(2026, 11, 16) }));
        // Two visits a day count without the time between them (task 19).
        var twice = week with { Days = [.. week.Days.Select(d => d with { Leaves = new(9, 0), Returns = new(15, 30), LeavesAgain = new(17, 0) })] };
        Assert.Equal(20 * 150, UsualMinutes(twice));
    }

    private static int? UsualMinutes(params UsualWeekRow[] weeks) =>
        ClaimChildren.UsualMinutes(weeks, November, November.AddDays(29), ClaimChildren.ClosedTimes(null, November, November.AddDays(29)));

    /// <summary>A day in the centre's calendar, for the whole centre or for one room.</summary>
    private static CalendarEntry Entry(CalendarKind kind, DateOnly day, string title, TimeOnly? endsAt = null, Guid? room = null, bool isUnplanned = false) =>
        new(Guid.NewGuid(), kind, day, day, title, EndsAt: endsAt, RoomIds: room is { } id ? [id] : null, IsUnplanned: isUnplanned);

    [Fact]
    public void UsualHours_LeaveOutTheTimeTheCentrePlansToBeClosed_ButNotAnUnexpectedClosingOrADayWithoutSchool()
    {
        var week = Week(new(8, 0), new(16, 0));
        int? With(params CalendarEntry[] entries) =>
            ClaimChildren.UsualMinutes([week], November, November.AddDays(29), ClaimChildren.ClosedTimes(new(entries), November, November.AddDays(29)), Foxes);

        Assert.Equal(20 * 480, With());
        Assert.Equal(19 * 480, With(Entry(CalendarKind.Closed, new(2026, 11, 20), "Staff training")));
        Assert.Equal(19 * 480, With(Entry(CalendarKind.Closed, new(2026, 11, 20), "Staff training", room: Foxes)));
        Assert.Equal(20 * 480, With(Entry(CalendarKind.Closed, new(2026, 11, 20), "Staff training", room: Owls)));
        // Closed on a holiday that is in both lists counts once.
        Assert.Equal(20 * 480, With(Entry(CalendarKind.Closed, new(2026, 11, 11), "Remembrance Day")));
        Assert.Equal((20 * 480) - 180, With(Entry(CalendarKind.ClosesEarly, new(2026, 11, 20), "Staff party", new(13, 0))));
        Assert.Equal(20 * 480, With(Entry(CalendarKind.Closed, new(2026, 11, 20), "No heating", isUnplanned: true)));
        Assert.Equal(20 * 480, With(Entry(CalendarKind.NoSchool, new(2026, 11, 20), "Professional development day")));
    }

    [Fact]
    public void AnUnexpectedClosing_ExplainsTheHoursMissing()
    {
        // 5 hours a day: 100 hours in November's 20 days. Two weeks closed by a flood leave 50.
        var facts = Facts(Week(new(8, 0), new(13, 0))) with { RoomId = Foxes };
        var came = Weekdays().Take(10).ToList();
        ClaimChild With(bool isUnplanned, Guid? room = null) => ClaimChildren.Line(facts, [.. Came(came, 8, 13).Stays], new HashSet<DateOnly>(), [], November, Dec10, Calgary,
            new([.. Weekdays().Skip(10).Select(d => Entry(CalendarKind.Closed, d, "Flood", room: room, isUnplanned: isUnplanned))]));

        Assert.Equal(6000, With(isUnplanned: true).UsualMinutes);
        Assert.Empty(With(isUnplanned: true).Notes);
        Assert.Contains("the days marked absent don't explain it", Assert.Single(With(isUnplanned: true, room: Owls).Notes).Text, StringComparison.Ordinal);
        // Planned, the hours expected are lower to begin with, and the page says to ask.
        var planned = With(isUnplanned: false);
        Assert.Equal(3000, planned.UsualMinutes);
        Assert.StartsWith("Their usual hours come to 50.00 h without the time the centre is closed, general holidays included, and 105.00 h with it.",
            Assert.Single(planned.Notes).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AFullMonth_ThatFitsItsRegistration_HasNothingToCheck()
    {
        var line = Line(Facts(Week(new(8, 0), new(16, 0))), Came(Weekdays(), 8, 16));
        Assert.Equal((9600, 9600, 20), (line.UsualMinutes, line.AttendedMinutes, line.DaysAttended));
        Assert.Empty(line.Notes);
    }

    [Fact]
    public void AChildWhoNeverCame_IsClaimedWithZeroHours()
    {
        var note = Assert.Single(Line(Facts(Week(new(8, 0), new(16, 0))), Read([])).Notes);
        Assert.Equal(("Didn't come this month: enter 0 hours. If they have left, end their registration in the portal.", true), (note.Text, note.ToCheck));
        // While the month is still running it says nothing about them.
        Assert.Empty(Line(Facts(Week(new(8, 0), new(16, 0))), Read([]), today: Nov2).Notes);
    }

    [Fact]
    public void FewerHoursThanUsual_AreToCheck_UnlessTheDaysAwayWereMarkedAbsent()
    {
        var facts = Facts(Week(new(8, 0), new(16, 0)));
        var came = Weekdays().Take(8).ToList();
        var note = Assert.Single(Line(facts, Came(came, 8, 16)).Notes);
        Assert.Equal("Came 64.00 h, less than their usual 160.00 h, and the days marked absent don't explain it. If this is their new routine, change their usual week and their registration.", note.Text);
        // Two weeks off sick don't change what a child is registered for.
        var away = Weekdays().Skip(8).ToList();
        Assert.Empty(Line(facts, Came(came, 8, 16, away)).Notes);
    }

    [Fact]
    public void MoreHoursThanUsual_IntoTheNextBand_AreToCheck()
    {
        var note = Assert.Single(Line(Facts(Week(new(8, 0), new(12, 0))), Came(Weekdays(), 8, 14)).Notes);
        Assert.Equal("Came 120.00 h, more than their usual 80.00 h. If this is their new routine, change their usual week and their registration.", note.Text);
    }

    [Fact]
    public void WhereAHolidayDecidesTheBand_TheDirectorIsSentToTheClaimsUnit()
    {
        // 4 h 48 min a day: 96 hours without Remembrance Day, 100.8 with it.
        var note = Assert.Single(Line(Facts(Week(new(8, 0), new(12, 48))), Came(Weekdays(), 8, 13)).Notes, n => n.Text.Contains("holidays", StringComparison.Ordinal));
        Assert.Equal("Their usual hours come to 96.00 h without the time the centre is closed, general holidays included, and 100.80 h with it. Ask the Child Care Claims Unit at 1-855-638-6121 whether to register them for 50 to 99 hours or 100 hours or more.", note.Text);
    }

    [Fact]
    public void ANewUsualWeek_AndAPartMonth_SayWhatToRegisterTheChildFor()
    {
        // Full days until the end of October, whose 22 weekdays include Thanksgiving, then mornings.
        var changed = Facts(Week(new(8, 0), new(16, 0), starts: new(2026, 1, 5)), Week(new(8, 0), new(12, 0), starts: November));
        Assert.Equal("Their usual hours come to 80.00 h this month and 168.00 h the month before: change their registration to 50 to 99 hours.",
            Assert.Single(Line(changed, Came(Weekdays(), 8, 12)).Notes).Text);

        // Started on November 23: six weekdays of eight hours.
        var started = Facts(Week(new(8, 0), new(16, 0), starts: new(2026, 11, 23))) with { FirstDay = new(2026, 11, 23) };
        Assert.Equal("Started on November 23, 2026: for this month, register them for under 50 hours, which the grant doesn't cover.",
            Assert.Single(Line(started, Came(Weekdays().Where(d => d.Day >= 23), 8, 16)).Notes).Text);
        // The month after, the registration has to go up.
        var december = new DateOnly(2026, 12, 1);
        var stays = Came(Weekdays(december), 8, 16);
        Assert.StartsWith("Their usual hours come to 176.00 h this month and 48.00 h the month before: change their registration to 100 hours or more.",
            ClaimChildren.Line(started, [.. stays.Stays], new HashSet<DateOnly>(), [], december, new DateOnly(2027, 1, 4), Calgary).Notes[0].Text, StringComparison.Ordinal);

        // Moved to another centre after the 6th.
        var left = Facts(Week(new(8, 0), new(16, 0))) with { LastDay = new(2026, 11, 6) };
        Assert.Equal("Left on November 6, 2026: for this month, register them for under 50 hours, which the grant doesn't cover.",
            Assert.Single(Line(left, Came(Weekdays().Where(d => d.Day <= 6), 8, 16)).Notes).Text);

        // Starting on the first weekday of the month is a full month.
        Assert.Empty(Line(Facts(Week(new(8, 0), new(16, 0), starts: Nov2)) with { FirstDay = Nov2 }, Came(Weekdays(), 8, 16)).Notes);
    }

    [Fact]
    public void OnlyDaycareIsCheckedAgainstTheUsualWeek()
    {
        foreach (var program in new[] { CareProgram.OutOfSchoolCare, CareProgram.PreschoolCare })
        {
            var line = Line(Facts(Week(new(15, 15), new(17, 20))) with { Program = program }, Came(Weekdays(), 15, 17));
            Assert.Null(line.UsualMinutes);
            Assert.Empty(line.Notes);
        }
        Assert.Equal("No usual week on file, so Alaga can't check their registration.", Assert.Single(Line(Facts(), Came(Weekdays(), 8, 16)).Notes).Text);
    }

    [Fact]
    public void HoursByHand_AreAddedToWhatTheCheckInsSay_AndNeverGoBelowZero()
    {
        var facts = Facts(Week(new(8, 0), new(16, 0)));
        var came = Came(Weekdays(), 8, 16);
        Assert.Equal(9600 + 450, Line(facts, came, byHand: [ByHand(ClaimHoursKind.Attendance, 450)]).AttendedMinutes);
        Assert.Equal(0, Line(facts, came, byHand: [ByHand(ClaimHoursKind.Attendance, -20000)]).AttendedMinutes);
    }

    // An educator's hours.

    [Fact]
    public void AnEducatorsHours_AreTheTimeClocks_LessTheBreak()
    {
        var line = Hours(Person(), [Shift(Nov2, 8, 0, 16, 30, breakFrom: 12)], [InRoom(Nov2, 8, 5, 16, 25)]);
        var day = Assert.Single(line.Days);
        Assert.Equal(("8:00 AM to 4:30 PM, break 30 min", 480, 480, 0), (day.Times, day.WorkedMinutes, day.ChildcareMinutes, day.AdministrativeMinutes));
        Assert.Empty(day.Notes);
        Assert.Equal((480, 0, 0, 0), (line.ChildcareMinutes, line.AdministrativeMinutes, line.VacationMinutes, line.OverLimitMinutes));
        Assert.Null(line.WhyNot);
    }

    [Fact]
    public void TimeOutsideOpeningHours_IsLeftOut_AndTheDayStillAddsUp()
    {
        // Open 7:00 to 18:00: in 20 minutes early, out 45 minutes late.
        var day = Assert.Single(Hours(Person(), [Shift(Nov2, 6, 40, 18, 45)], [InRoom(Nov2, 7, 0, 18, 0)]).Days);
        Assert.Equal((725, 660), (day.WorkedMinutes, day.ChildcareMinutes));
        Assert.Equal(("Outside opening hours: 1.08 h left out", false), (Assert.Single(day.Notes).Text, day.Notes[0].ToCheck));
        // Two minutes before the doors open are left out too, without a word about it.
        var early = Assert.Single(Hours(Person(), [Shift(Nov2, 6, 58, 15, 0)], [InRoom(Nov2, 7, 0, 15, 0)]).Days);
        Assert.Equal((482, 480, 0), (early.WorkedMinutes, early.ChildcareMinutes, early.Notes.Count));
        // With no opening hours set, or none to set, every hour counts.
        Assert.Equal(725, Hours(Person(), [Shift(Nov2, 6, 40, 18, 45)], [InRoom(Nov2, 7, 0, 18, 0)], Open with { OpensAt = null, ClosesAt = null }).ChildcareMinutes);
        Assert.Equal(725, Hours(Person(), [Shift(Nov2, 6, 40, 18, 45)], [InRoom(Nov2, 7, 0, 18, 0)], Open with { IsOpen24Hours = true }).ChildcareMinutes);
    }

    [Fact]
    public void AGeneralHoliday_AndADayWithNoChildren_AreLeftOutWhole()
    {
        var (holiday, empty) = (new DateOnly(2026, 11, 11), new DateOnly(2026, 11, 7));
        var line = Hours(Person(), [Shift(holiday, 8, 0, 16, 0), Shift(empty, 9, 0, 12, 0)], [InRoom(holiday, 8, 0, 16, 0), InRoom(empty, 9, 0, 12, 0)]);
        Assert.Equal(0, line.ChildcareMinutes);
        Assert.Equal([("No child was checked in that day: 3.00 h left out", true), ("General holiday (Remembrance Day): 8.00 h left out", false)],
            line.Days.Select(d => (Assert.Single(d.Notes).Text, d.Notes[0].ToCheck)));
    }

    [Fact]
    public void ADayTheCalendarHasClosed_IsNothingToLookInto_AndAnEarlyClosingEndsTheDay()
    {
        var (training, party) = (new DateOnly(2026, 11, 20), new DateOnly(2026, 11, 27));
        var opening = Open with
        {
            DaysWithChildren = Open.DaysWithChildren.Where(d => d != training).ToHashSet(),
            Calendar = new([Entry(CalendarKind.Closed, training, "Staff training"), Entry(CalendarKind.ClosesEarly, party, "Staff party", new(13, 0))]),
        };
        var line = Hours(Person(), [Shift(training, 9, 0, 15, 0), Shift(party, 8, 0, 16, 0)], [InRoom(party, 8, 0, 13, 0)], opening);
        Assert.Equal([("Closed: Staff training: 6.00 h left out", false), ("Outside opening hours: 3.00 h left out", false)],
            line.Days.Select(d => (Assert.Single(d.Notes).Text, d.Notes[0].ToCheck)));
        Assert.Equal(300, line.ChildcareMinutes);
        // Children were there after all: the hours count, as they would without the calendar.
        Assert.Equal(360, Hours(Person(), [Shift(training, 9, 0, 15, 0)], [InRoom(training, 9, 0, 15, 0)], opening with { DaysWithChildren = Open.DaysWithChildren }).ChildcareMinutes);
        // In a centre that never closes the early closing still does.
        Assert.Equal(300, Hours(Person(), [Shift(party, 8, 0, 16, 0)], [InRoom(party, 8, 0, 13, 0)], opening with { IsOpen24Hours = true }).ChildcareMinutes);
    }

    [Fact]
    public void OnlyTheDaysWithACertificateCount_AndARenewalDoesntUndoTheOneBefore()
    {
        TimesheetDay[] days = [Shift(Nov2, 8, 0, 16, 0), Shift(Nov2.AddDays(1), 8, 0, 16, 0)];
        RoomStretch[] rooms = [InRoom(Nov2, 8, 0, 16, 0), InRoom(Nov2.AddDays(1), 8, 0, 16, 0)];
        var line = Hours(Person() with { Certificates = [(Nov2.AddDays(1), null)] }, days, rooms);
        Assert.Equal([0, 480], line.Days.Select(d => d.ChildcareMinutes));
        Assert.Equal("Not certified that day: 8.00 h left out", Assert.Single(line.Days[0].Notes).Text);
        Assert.Equal(960, Hours(Person() with { Certificates = [(new(2024, 5, 1), null), (Nov2.AddDays(1), null)] }, days, rooms).ChildcareMinutes);
        Assert.Equal(480, Hours(Person() with { Certificates = [(new(2024, 5, 1), Nov2)] }, days, rooms).ChildcareMinutes);
        // None on file: the level on the staff record is taken as it is, and the line says to record it.
        var none = Hours(Person() with { Certificates = [] }, days, rooms);
        Assert.Equal(960, none.ChildcareMinutes);
        Assert.Contains(none.Notes, n => n is { ToCheck: true, Text: "No certificate on file. Record it on their page, so an inspector can see it." });
    }

    [Fact]
    public void ASupervisorsTimeInARoom_IsChildcare_AndTheRestAdministrative()
    {
        // In a room for two stretches, one of them running past the clock out.
        var line = Hours(Person(StaffKind.Supervisor), [Shift(Nov2, 8, 0, 16, 0, breakFrom: 12)],
            [InRoom(Nov2, 9, 0, 10, 30), InRoom(Nov2, 15, 0, 16, 5)]);
        var day = Assert.Single(line.Days);
        Assert.Equal((450, 150, 300), (day.WorkedMinutes, day.ChildcareMinutes, day.AdministrativeMinutes));
        Assert.Empty(day.Notes);
        // Never signed out of the room: until the clock out, and no more.
        Assert.Equal((60, 390), (Hours(Person(StaffKind.Supervisor), [Shift(Nov2, 8, 0, 16, 0, breakFrom: 12)], [new(Educator, At(Nov2, 15), null)]) is var open
            ? open.ChildcareMinutes : 0, open.AdministrativeMinutes));
        // A supervisor who was in no room all day is in the office: nothing to check.
        var office = Hours(Person(StaffKind.Supervisor), [Shift(Nov2, 8, 0, 16, 0)], []);
        Assert.Equal((0, 480), (office.ChildcareMinutes, office.AdministrativeMinutes));
        Assert.Empty(office.Days[0].Notes);
    }

    [Fact]
    public void WhereTheClockAndTheRoomsDisagree_TheDayIsToCheck()
    {
        var (tuesday, wednesday) = (Nov2.AddDays(1), Nov2.AddDays(2));
        var line = Hours(Person(),
            [Shift(Nov2, 9, 0, 16, 0), Shift(tuesday, 8, 0, 16, 0)],
            // Monday: in the room an hour before clocking in. Tuesday: in none. Wednesday: never clocked in.
            [InRoom(Nov2, 8, 0, 16, 0), InRoom(wednesday, 8, 5, 15, 55)]);
        Assert.Equal(
        [
            "In a room for 1.00 h while not on the clock, which isn't counted",
            "Not signed in to any room. If it was training, take the hours off by hand",
            "In a room (8:05 AM to 3:55 PM) without clocking in, so not counted",
        ], line.Days.Select(d => Assert.Single(d.Notes).Text));
        Assert.All(line.Days, d => Assert.True(d.Notes[0].ToCheck));
        Assert.Equal([420, 480, 0], line.Days.Select(d => d.ChildcareMinutes));
        // Signing in a few minutes before clocking in is no disagreement.
        Assert.Empty(Hours(Person(), [Shift(Nov2, 8, 0, 16, 0)], [InRoom(Nov2, 7, 46, 16, 0)]).Days[0].Notes);
    }

    [Fact]
    public void AMissedClockOut_IsToCheck_UnlessItIsToday()
    {
        TimesheetDay Open(DateTimeOffset now) => Assert.Single(TimesheetRules.Days(
            [new SheetPunch(Guid.NewGuid(), TimePunchKind.ClockIn, At(Nov2, 8), false, false, null)], new Dictionary<DateOnly, int>(), Calgary, now));
        var missed = Hours(Person(), [Open(Later)], [InRoom(Nov2, 8, 0, 16, 0)]);
        Assert.Equal(("Clocked in at 8:00 AM with no clock out: not counted.", true), (Assert.Single(missed.Days[0].Notes).Text, missed.Days[0].Notes[0].ToCheck));
        var today = Hours(Person(), [Open(At(Nov2, 11))], [], today: Nov2);
        Assert.False(Assert.Single(today.Days[0].Notes).ToCheck);
    }

    [Fact]
    public void AShiftPastMidnight_IsLeftOutFromTheHolidayOn()
    {
        var tuesday = new DateOnly(2026, 11, 10);
        var night = Assert.Single(TimesheetRules.Days(
        [
            new SheetPunch(Guid.NewGuid(), TimePunchKind.ClockIn, At(tuesday, 22), false, false, null),
            new SheetPunch(Guid.NewGuid(), TimePunchKind.ClockOut, At(tuesday.AddDays(1), 6), false, false, null),
        ], new Dictionary<DateOnly, int>(), Calgary, Later));
        var line = Hours(Person(), [night], [new(Educator, At(tuesday, 22), At(tuesday.AddDays(1), 6))], Open with { IsOpen24Hours = true });
        var day = Assert.Single(line.Days);
        Assert.Equal((480, 120, "General holiday (Remembrance Day): 6.00 h left out"), (day.WorkedMinutes, day.ChildcareMinutes, Assert.Single(day.Notes).Text));
    }

    [Fact]
    public void SecondsOnTheClock_NeverMakeADayMissAMinute()
    {
        // In at 6:59:40 and out at 18:00:50, with a break of 29 minutes and 50 seconds, open 7:00 to 18:00.
        var (@in, @out) = (At(Nov2, 6, 59).AddSeconds(40), At(Nov2, 18).AddSeconds(50));
        var sheet = Assert.Single(TimesheetRules.Days(
        [
            new SheetPunch(Guid.NewGuid(), TimePunchKind.ClockIn, @in, false, false, null),
            new SheetPunch(Guid.NewGuid(), TimePunchKind.BreakStart, At(Nov2, 12), false, false, null),
            new SheetPunch(Guid.NewGuid(), TimePunchKind.BreakEnd, At(Nov2, 12, 29).AddSeconds(50), false, false, null),
            new SheetPunch(Guid.NewGuid(), TimePunchKind.ClockOut, @out, false, false, null),
        ], new Dictionary<DateOnly, int>(), Calgary, Later));
        var day = Assert.Single(Hours(Person(), [sheet], [InRoom(Nov2, 7, 0, 18, 0)]).Days);
        Assert.InRange(day.WorkedMinutes - day.ChildcareMinutes, 0, 2);
        Assert.Empty(day.Notes);
        // A holiday leaves nothing, not even the odd minute.
        Assert.Equal(0, Hours(Person(), [sheet], [], Open with { Holidays = new Dictionary<DateOnly, string> { [Nov2] = "Labour Day" } }).ChildcareMinutes);
    }

    [Theory]
    [InlineData(StaffKind.Employee, null, false, "No certificate, so no hours can be claimed yet")]
    [InlineData(StaffKind.StudentOrVolunteer, 1, true, "Not a paid employee")]
    [InlineData(StaffKind.DutyParent, null, false, "Not a paid employee")]
    [InlineData(StaffKind.Other, 1, false, "Doesn't count toward the ratios. If they did for some hours, add those by hand")]
    [InlineData(StaffKind.Other, 1, true, null)]
    [InlineData(StaffKind.Employee, 1, false, null)]
    [InlineData(StaffKind.StudentEmployee, 2, false, null)]
    [InlineData(StaffKind.Supervisor, 3, false, null)]
    public void OnlyPaidCertifiedEducators_AreOnTheClaim(StaffKind kind, int? level, bool hasByHand, string? expected) =>
        Assert.Equal(expected, ClaimEducators.WhyNot(kind, level, hasByHand));

    [Fact]
    public void ACookWhoFilledIn_IsClaimedForTheHoursAddedByHandOnly()
    {
        var cook = Person(StaffKind.Other);
        Assert.NotNull(Hours(cook, [Shift(Nov2, 8, 0, 16, 0)], []).WhyNot);
        var line = Hours(cook, [Shift(Nov2, 8, 0, 16, 0)], [], byHand: [ByHand(ClaimHoursKind.Childcare, 90)]);
        Assert.Equal((null, 90, 0), (line.WhyNot, line.ChildcareMinutes, line.Days.Count));
    }

    [Fact]
    public void NoMoreThan181Hours_AreClaimed_WithVacationCutFirst()
    {
        Assert.Equal((10860, 0, 0, 0), ClaimEducators.Limit(10860, 0, 0));
        Assert.Equal((10000, 500, 360, 640), ClaimEducators.Limit(10000, 500, 1000));
        Assert.Equal((10000, 860, 0, 640), ClaimEducators.Limit(10000, 1000, 500));
        Assert.Equal((10860, 0, 0, 1240), ClaimEducators.Limit(11000, 1000, 100));

        // 20 days of ten hours, less the holiday.
        var line = Hours(Person(), [.. Weekdays().Select(d => Shift(d, 7, 30, 17, 30))], [.. Weekdays().Select(d => InRoom(d, 7, 30, 17, 30))]);
        Assert.Equal((10860, 1140), (line.ChildcareMinutes, line.OverLimitMinutes));
        Assert.Contains(line.Notes, n => n.Text == "Only 181 hours a month can be claimed, so 19.00 h is left out.");
    }

    [Fact]
    public void TheWage_IsTheOneAtTheEndOfTheMonth_AndAChangeIsMentioned()
    {
        var (old, raise, later) = (Wage(new(2025, 1, 1), 20.50m), Wage(new(2026, 11, 16), 22m), Wage(new(2026, 12, 1), 25m));
        var line = Hours(Person() with { Wages = [later, raise, old] }, [], []);
        Assert.Equal(raise, line.Wage);
        Assert.Equal(("Their wage changed on November 16, 2026. It was $20.50 before.", false), (Assert.Single(line.Notes).Text, line.Notes[0].ToCheck));
        // Someone who left on the 10th was never paid the raise.
        Assert.Equal(old, Hours(Person() with { Wages = [later, raise, old], EndDate = new(2026, 11, 10) }, [], []).Wage);
        Assert.Contains(Hours(Person() with { Wages = [later] }, [], []).Notes, n => n is { ToCheck: true, Text: "No wage recorded. The claim asks for it." });
        // Two recorded for the same day: the later correction stands.
        var correction = Wage(new(2026, 11, 16), 22.25m) with { RecordedAtUtc = Later.AddHours(1) };
        Assert.Equal(correction, ClaimEducators.WageOn([raise, correction], Dec10));
    }

    [Fact]
    public void PaidVacation_IsAskedAbout_OnlyForSomeoneOnASalary()
    {
        var off = Person() with { TimeOff = [(new(2026, 11, 16), new(2026, 11, 20))], Wages = [Wage(new(2025, 1, 1), 30m, salaried: true)] };
        var note = Assert.Single(Hours(off, [], []).Notes);
        Assert.Equal(("Approved time off: Monday, November 16 to Friday, November 20. If it was paid vacation, add the hours.", true), (note.Text, note.ToCheck));
        var added = Hours(off, [], [], byHand: [ByHand(ClaimHoursKind.Vacation, 2400)]);
        Assert.Equal(2400, added.VacationMinutes);
        Assert.Empty(added.Notes);
        Assert.Empty(Hours(off with { Wages = [Wage(new(2025, 1, 1), 30m)] }, [], []).Notes);
    }

    // What can be entered.

    [Fact]
    public void AWage_NeedsAnAmountInCentsAndADay()
    {
        Assert.Empty(MonthlyClaimRules.CheckWage(new(21.75m, Dec10, false), Dec10));
        Assert.Equal(["Enter the hourly wage.", "Choose the first day of this wage."], MonthlyClaimRules.CheckWage(new(null, null, false), Dec10));
        Assert.Equal(["Enter the hourly wage."], MonthlyClaimRules.CheckWage(new(0m, Dec10, false), Dec10));
        Assert.Equal(["Check the wage: it is over $200.00 an hour."], MonthlyClaimRules.CheckWage(new(2175m, Dec10, false), Dec10));
        Assert.Equal(["Enter the wage in dollars and cents."], MonthlyClaimRules.CheckWage(new(21.755m, Dec10, false), Dec10));
        Assert.Equal(["The first day can't be more than a year away."], MonthlyClaimRules.CheckWage(new(21.75m, new(2037, 1, 1), false), Dec10));
    }

    [Fact]
    public void HoursByHand_FitWhoTheyAreFor()
    {
        HoursInput Input(ClaimHoursKind? kind, decimal? hours = 2, string? why = "Staff meeting") => new(kind, hours, why);
        IReadOnlyList<string> Check(HoursInput input, StaffKind? staff = StaffKind.Employee, bool salaried = false, int vacation = 0) =>
            MonthlyClaimRules.CheckHours(input, staff, salaried, vacation, November);
        Assert.Empty(Check(Input(ClaimHoursKind.Childcare)));
        Assert.Empty(Check(Input(ClaimHoursKind.Childcare, -7.5m)));
        Assert.Empty(Check(Input(ClaimHoursKind.Attendance), staff: null));
        Assert.Empty(Check(Input(ClaimHoursKind.Administrative), StaffKind.Supervisor));
        Assert.Empty(Check(Input(ClaimHoursKind.Vacation, 40), salaried: true, vacation: 80 * 60));
        Assert.Equal(["Choose the kind of hours.", "Enter the hours.", "Say why."], Check(Input(null, null, " ")));
        Assert.Equal(["Choose the kind of hours."], Check(Input(ClaimHoursKind.Attendance)));
        Assert.Equal(["Choose the kind of hours."], Check(Input(ClaimHoursKind.Childcare), staff: null));
        Assert.Equal(["Administrative hours can be claimed only for the program supervisor."], Check(Input(ClaimHoursKind.Administrative)));
        Assert.Equal(["Vacation hours can be claimed only for someone on a salary. Record that with their wage first."], Check(Input(ClaimHoursKind.Vacation)));
        Assert.Equal(["Only 120 vacation hours a year can be claimed, and 90.00 h of 2026 are on a claim already."], Check(Input(ClaimHoursKind.Vacation, 40), salaried: true, vacation: 90 * 60));
        Assert.Equal(["Enter the vacation hours taken. To correct an entry, remove it."], Check(Input(ClaimHoursKind.Vacation, -8), salaried: true));
        Assert.Equal(["That is more hours than a month has."], Check(Input(ClaimHoursKind.Childcare, 99_999_999_999m)));
        Assert.Equal(["Enter the hours."], Check(Input(ClaimHoursKind.Childcare, 0.001m)));
        Assert.Equal((450, 435, -90), (MonthlyClaimRules.MinutesOf(7.5m), MonthlyClaimRules.MinutesOf(7.25m), MonthlyClaimRules.MinutesOf(-1.5m)));
    }

    [Fact]
    public void AClaimIsMarkedAsSent_OnlyOnceItsMonthIsOver()
    {
        Assert.Empty(MonthlyClaimRules.CheckSent(new(new(2026, 12, 4), "C-1"), November, Dec10));
        Assert.Equal(["Choose the day it was sent."], MonthlyClaimRules.CheckSent(new(null, null), November, Dec10));
        Assert.Equal(["The portal takes this claim from December 1, 2026."], MonthlyClaimRules.CheckSent(new(new(2026, 11, 30), null), November, Dec10));
        Assert.Equal(["The day it was sent can't be in the future."], MonthlyClaimRules.CheckSent(new(new(2026, 12, 11), null), November, Dec10));
        Assert.Equal(["Keep the confirmation number to 100 characters."], MonthlyClaimRules.CheckSent(new(Dec10, new('1', 101)), November, Dec10));
    }

    [Fact]
    public void AfterItWasSent_WhatHasChangedSince_IsSaidInWords()
    {
        var (maya, leo, new1, grace, ben) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var sent = new SentLines([new(maya, "Maya", 9600), new(leo, "Leo", 600)], [new(grace, "Grace", 9000, 60, 0, 21.5m), new(ben, "Ben", 300, 0, 0, null)]);
        Assert.Empty(MonthlyClaimRules.Changes(sent, sent));
        var now = new SentLines(
            [new(maya, "Maya", 10080), new(new1, "Ida", 480)],
            [new(grace, "Grace", 9000, 0, 480, 22m), new(ben, "Ben", 300, 0, 0, 18m)]);
        Assert.Equal(
        [
            "Maya: hours attended were 160.00, now 168.00",
            "Leo: hours attended were 10.00, now 0.00",
            "Ida: hours attended were 0.00, now 8.00",
            "Grace: administrative hours were 1.00, now 0.00",
            "Grace: vacation hours were 0.00, now 8.00",
            "Grace: hourly wage was $21.50, now $22.00",
            "Ben: hourly wage was not recorded, now $18.00",
        ], MonthlyClaimRules.Changes(sent, now));
    }

    [Fact]
    public void TheListToCheck_SaysEachThingOnce_WithItsDays()
    {
        var days = Weekdays().Take(5).ToList();
        var child = Line(Facts(), Read(days.Select(d => ChildEvent(AttendanceKind.ChildCheckedIn, d, 8, 0, Foxes))));
        var educator = Hours(Person(), [Shift(Nov2, 8, 0, 16, 0)], []);
        var sheet = new ClaimSheet(Guid.NewGuid(), "Prairie Sky", "America/Edmonton", November, Dec10, true, false, [child], [educator], [], [], [], false);
        var checks = MonthlyClaimRules.Checks(sheet);
        Assert.Equal(
        [
            ("No usual week on file, so Alaga can't check their registration.", Child, "Poppy Lindgren", null),
            ("Never checked out, so not counted", Child, "Poppy Lindgren", "Nov 2, Nov 3, Nov 4 and 2 more days"),
            ("Not signed in to any room. If it was training, take the hours off by hand", Educator, "Tala Cruz", "Nov 2"),
        ], checks.Select(c => (c.Text, Assert.Single(c.People).Id, c.People[0].Name, c.People[0].Days)));
        // Two children with the same thing to do are named together.
        var other = child with { Id = Guid.NewGuid(), Name = "Leo Tran", Days = [] };
        Assert.Equal([["Poppy Lindgren", "Leo Tran"], ["Poppy Lindgren"], ["Tala Cruz"]],
            MonthlyClaimRules.Checks(sheet with { Children = [child, other] }).Select(c => c.People.Select(p => p.Name).ToArray()));
        Assert.True(sheet.IsOver);
        Assert.Equal((0, 480, 21.5m), (sheet.Lines.Children[0].Minutes, sheet.Lines.Educators[0].ChildcareMinutes, sheet.Lines.Educators[0].HourlyRate));
    }

    [Fact]
    public void InTheAuditLog_AWageShowsNoAmount_AndHoursSayWhy()
    {
        var wage = AuditWords.Describe("StaffWage", AuditAction.Added,
            """{"StaffMemberId":{"new":"6f2a3a3e-0000-4000-8000-000000000001"},"StartsOn":{"new":"2026-11-16"},"HourlyRate":{"new":21.5},"IsSalaried":{"new":false}}""", "Grace Mensah");
        Assert.Equal(("Hourly wage recorded: Grace Mensah", "From: November 16, 2026"), (wage.Summary, Assert.Single(wage.Details)));
        var hours = AuditWords.Describe("ClaimHours", AuditAction.Added,
            """{"Kind":{"new":"Attendance"},"Minutes":{"new":465},"Month":{"new":"2026-11-01"},"Reason":{"new":"Left at 4:15, per her mother"}}""", "Kofi Asante");
        Assert.Equal("Hours added to the claim by hand: Kofi Asante", hours.Summary);
        Assert.Equal(["Hours attended: 7.75 h", "For: November 2026", "Reason: Left at 4:15, per her mother"], hours.Details);
        Assert.Equal("Hours added by hand taken off the claim: Kofi Asante",
            AuditWords.Describe("ClaimHours", AuditAction.Modified, """{"TakenBackByName":{"old":null,"new":"Olive"}}""", "Kofi Asante").Summary);
        var sent = AuditWords.Describe("MonthlyClaim", AuditAction.Added,
            """{"Month":{"new":"2026-11-01"},"SentOn":{"new":"2026-12-04"},"Reference":{"new":"C-1042"},"Lines":{"new":"{}"}}""", null);
        Assert.Equal("Monthly claim marked as sent: November 2026", sent.Summary);
        Assert.Equal(["Sent on: December 4, 2026", "Confirmation number: C-1042"], sent.Details);
        Assert.Equal("Monthly claim no longer marked as sent: November 2026",
            AuditWords.Describe("MonthlyClaim", AuditAction.Modified, """{"TakenBackByName":{"old":null,"new":"Olive"}}""", "November 2026").Summary);
    }

    [Fact]
    public void DaysTheFamilySaidTheyreAway_CountAsAbsent_WhenTheChildWouldHaveCome()
    {
        // Gaps in the plan, task 2. Away from Friday, November 6 to Thursday, November 12, with a weekend and Remembrance Day in it.
        var week = Week(new(8, 0), new(16, 0));
        AttendanceNoticeRecord away = new(Guid.NewGuid(), Child, AttendanceNoticeKind.Away, new(2026, 11, 6), new(2026, 11, 12), Reason: AwayReason.Vacation)
        {
            RecordedAtUtc = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero),
        };
        IReadOnlyList<DateOnly> Days(IReadOnlyCollection<AttendanceNoticeRecord> notices, IReadOnlyList<UsualWeekRow> weeks, DateOnly? to = null) =>
            [.. ClaimChildren.AwayDays(notices, weeks, November, to ?? new(2026, 11, 30)).Order()];
        DateOnly[] expected = [new(2026, 11, 6), new(2026, 11, 9), new(2026, 11, 10), new(2026, 11, 12)];
        Assert.Equal(expected, Days([away], [week]));
        // Not a day still to come, nor one they came after all, nor without knowing which days they come.
        Assert.Equal(expected[..2], Days([away], [week], to: new(2026, 11, 9)));
        Assert.Equal(expected[..1], Days([away with { TakenBackAtUtc = Later, TakenBackFrom = new(2026, 11, 9) }], [week]));
        Assert.Empty(Days([away], []));
        // A week that starts later is the best there is for a day before it.
        Assert.Equal(expected, Days([away], [Week(new(8, 0), new(16, 0), new(2026, 11, 16))]));

        // So the days the family told about explain why the child came less than usual.
        var came = Came(Weekdays().Where(d => d < new DateOnly(2026, 11, 6) || d > new DateOnly(2026, 11, 20)), 8, 16);
        var absences = Weekdays().Where(d => d > new DateOnly(2026, 11, 12) && d <= new DateOnly(2026, 11, 20));
        ClaimChild Of(IEnumerable<DateOnly> absent) => ClaimChildren.Line(Facts(week), [.. came.Stays], absent.ToHashSet(), [], November, Dec10, Calgary);
        Assert.Contains(Of([]).Notes, n => n.Text.Contains("don't explain it", StringComparison.Ordinal));
        var line = Of(absences.Concat(Days([away], [week])));
        Assert.Empty(line.Notes);
        Assert.Equal("Absent", line.Days.Single(d => d.Day == new DateOnly(2026, 11, 9)).Times);
    }

    // Helpers.

    /// <summary>November's weekdays without Remembrance Day, or another month's without its holidays.</summary>
    private static List<DateOnly> Weekdays(DateOnly? month = null)
    {
        var first = month ?? November;
        var holidays = ClaimChildren.Holidays(first, first.AddMonths(1));
        return [.. Enumerable.Range(0, first.AddMonths(1).DayNumber - first.DayNumber).Select(first.AddDays)
            .Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && !holidays.ContainsKey(d))];
    }

    private static UsualWeekRow Week(TimeOnly arrives, TimeOnly leaves, DateOnly? starts = null) => new(
        Guid.NewGuid(), starts ?? new DateOnly(2026, 1, 5),
        [.. UsualWeekRules.Week.Take(5).Select(d => new ScheduleDay(d, arrives, leaves))], Later, "Olive");

    private static ClaimChildFacts Facts(params UsualWeekRow[] weeks) =>
        new(Child, "Poppy Lindgren", null, new(2024, 6, 1), CareProgram.DayCare, new(2026, 1, 5), null, weeks);

    private static ClaimAttendance Came(IEnumerable<DateOnly> days, int from, int to, IEnumerable<DateOnly>? absent = null) => Read(
        days.SelectMany(d => new[] { ChildEvent(AttendanceKind.ChildCheckedIn, d, from, 0, Foxes), ChildEvent(AttendanceKind.ChildCheckedOut, d, to) })
            .Concat((absent ?? []).Select(d => ChildEvent(AttendanceKind.ChildAbsent, d, 9))));

    private static ClaimChild Line(ClaimChildFacts facts, ClaimAttendance attendance, DateOnly? today = null, IReadOnlyList<ClaimAdjustment>? byHand = null) =>
        ClaimChildren.Line(facts, [.. attendance.Stays], attendance.Absences.Select(a => a.Day).ToHashSet(), byHand ?? [], November, today ?? Dec10, Calgary);

    private static ClaimAdjustment ByHand(ClaimHoursKind kind, int minutes) => new(Guid.NewGuid(), kind, minutes, "Because", Later, "Olive");

    private static WageRow Wage(DateOnly starts, decimal rate, bool salaried = false) => new(Guid.NewGuid(), starts, rate, salaried, Later, "Olive");

    private static ClaimStaffFacts Person(StaffKind kind = StaffKind.Employee) =>
        new(Educator, "Tala Cruz", kind, 2, "AB-1", null, [(new(2024, 5, 1), null)], [Wage(new(2025, 1, 1), 21.5m)], []);

    private static readonly ClaimOpening Open = new(new(7, 0), new(18, 0), false, ClaimChildren.Holidays(November, November), Weekdays().Append(new(2026, 11, 11)).ToHashSet());

    private static ClaimEducator Hours(
        ClaimStaffFacts person, IReadOnlyList<TimesheetDay> days, IReadOnlyList<RoomStretch> rooms, ClaimOpening? opening = null,
        IReadOnlyList<ClaimAdjustment>? byHand = null, DateOnly? today = null) =>
        ClaimEducators.Line(person, days, rooms, byHand ?? [], opening ?? Open, November, today ?? Dec10, Calgary);

    private static RoomStretch InRoom(DateOnly day, int fromHour, int fromMinute, int toHour, int toMinute) =>
        new(Educator, At(day, fromHour, fromMinute), At(day, toHour, toMinute));

    /// <summary>A day on the timesheet, with a half-hour break if asked for.</summary>
    private static TimesheetDay Shift(DateOnly day, int fromHour, int fromMinute, int toHour, int toMinute, int? breakFrom = null)
    {
        SheetPunch Punch(TimePunchKind kind, DateTimeOffset at) => new(Guid.NewGuid(), kind, at, false, false, null);
        List<SheetPunch> punches = [Punch(TimePunchKind.ClockIn, At(day, fromHour, fromMinute)), Punch(TimePunchKind.ClockOut, At(day, toHour, toMinute))];
        if (breakFrom is { } hour)
        {
            punches.AddRange([Punch(TimePunchKind.BreakStart, At(day, hour)), Punch(TimePunchKind.BreakEnd, At(day, hour, 30))]);
        }
        return Assert.Single(TimesheetRules.Days(punches, new Dictionary<DateOnly, int>(), Calgary, Later));
    }
}
