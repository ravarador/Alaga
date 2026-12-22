using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Inspection;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.6, task 1: the inspection dashboard's period, and how it reads what it finds.</summary>
public class InspectionRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");
    private static readonly DateOnly Today = new(2026, 12, 6);

    [Fact]
    public void ThePeriod_IsUpToAYear_EndingNoLaterThanToday_AndOpensOnThe30DaysToToday()
    {
        Assert.Equal(new DateOnly(2026, 11, 7), InspectionRules.DefaultFrom(Today));
        Assert.Null(InspectionRules.CheckPeriod(InspectionRules.DefaultFrom(Today), Today, Today));
        Assert.Null(InspectionRules.CheckPeriod(Today, Today, Today));
        Assert.Null(InspectionRules.CheckPeriod(Today.AddDays(-365), Today, Today));

        Assert.Equal("Choose the first and last day.", InspectionRules.CheckPeriod(null, Today, Today));
        Assert.Equal("Choose the first and last day.", InspectionRules.CheckPeriod(Today, null, Today));
        Assert.Equal("The first day must be on or before the last.", InspectionRules.CheckPeriod(Today, Today.AddDays(-1), Today));
        Assert.Equal("The last day can't be after today.", InspectionRules.CheckPeriod(Today, Today.AddDays(1), Today));
        Assert.Equal("Choose a period of at most 366 days.", InspectionRules.CheckPeriod(Today.AddDays(-366), Today, Today));
    }

    [Fact]
    public void OnlyInfantAndToddlerRooms_MustHaveSleepChecks()
    {
        Assert.True(InspectionRules.NeedsSleepChecks(AgeGroup.Infant));
        Assert.True(InspectionRules.NeedsSleepChecks(AgeGroup.Toddler));
        Assert.False(InspectionRules.NeedsSleepChecks(AgeGroup.Preschool));
        Assert.False(InspectionRules.NeedsSleepChecks(AgeGroup.Kindergarten));
    }

    [Fact]
    public void WhatWasFound_ReadsPlainly()
    {
        Assert.Equal("Nothing missing in these records.", InspectionRules.Summary(0));
        Assert.Equal("1 thing to look at.", InspectionRules.Summary(1));
        Assert.Equal("4 things to look at.", InspectionRules.Summary(4));
        Assert.Equal("November 7, 2026 to December 6, 2026", InspectionRules.Period(new DateOnly(2026, 11, 7), Today));
        Assert.Equal("December 6, 2026", InspectionRules.Period(Today, Today));

        var at = TimesheetRules.UtcOf(new DateOnly(2026, 12, 2), new TimeOnly(10, 30), Toronto);
        UnsignedIncident Incident(DateTimeOffset? emailed, int? count) => new(Guid.NewGuid(), Guid.NewGuid(), "Maya Santos", at, "Playground", emailed, count);
        Assert.Equal("The family wasn't emailed; not signed.", InspectionRules.FamilyText(Incident(null, null), Toronto));
        Assert.Equal("No guardian has an email address, so the family wasn't emailed; not signed.", InspectionRules.FamilyText(Incident(at, 0), Toronto));
        Assert.StartsWith("Emailed to the family ", InspectionRules.FamilyText(Incident(at.AddMinutes(1), 2), Toronto));
        Assert.EndsWith("; not signed.", InspectionRules.FamilyText(Incident(at.AddMinutes(1), 2), Toronto));
    }

    [Fact]
    public void AGap_SaysWhenAndHowLong_AndTheRoomsInterval()
    {
        var asleep = TimesheetRules.UtcOf(new DateOnly(2026, 12, 2), new TimeOnly(13, 0), Toronto);
        var nap = new ReportEntryRecord(Guid.NewGuid(), Guid.NewGuid(), ReportEntryKind.Nap, asleep, asleep, StartedAtUtc: asleep);
        var closed = new SleepGapRow(nap.ChildId, "Isla Campbell", "Tiny Steps", 15, new SleepCheckGap(nap, asleep.AddMinutes(10), asleep.AddMinutes(42)));
        Assert.Equal("December 2, 2026: no check for 32 minutes, from 1:10 PM to 1:42 PM. Tiny Steps checks every 15 minutes.",
            InspectionRules.GapText(closed, Toronto, asleep.AddHours(5)));

        var open = closed with { Gap = new SleepCheckGap(nap, asleep.AddMinutes(10), null) };
        Assert.Equal("December 2, 2026: no check since 1:10 PM (290 minutes), and the nap hasn't been ended. Tiny Steps checks every 15 minutes.",
            InspectionRules.GapText(open, Toronto, asleep.AddHours(5)));
    }
    [Fact]
    public void MissedDrills_AreTheMonthsOfThePeriodWithNone_AndAnOverdueDrill()
    {
        // Fire drills on October 10, 2026 and in August, none in September or November; today is December 6.
        var held = new[] { (SafetyDrillKind.FireDrill, new DateOnly(2026, 8, 10)), (SafetyDrillKind.FireDrill, new DateOnly(2026, 10, 10)) };
        var statuses = DrillRules.Statuses(held, Today, Provinces.Ontario);
        Assert.Equal(
            ["No fire drill recorded in November 2026 (O. Reg. 137/15, s. 68(2))."],
            InspectionRules.DrillGaps(statuses, InspectionRules.DefaultFrom(Today), Today).Select(g => g.Text));
        Assert.Equal(
            ["No fire drill recorded in September 2026 (O. Reg. 137/15, s. 68(2)).", "No fire drill recorded in November 2026 (O. Reg. 137/15, s. 68(2))."],
            InspectionRules.DrillGaps(statuses, new DateOnly(2026, 9, 15), Today).Select(g => g.Text));
        Assert.Empty(InspectionRules.DrillGaps(statuses, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)));

        // In April 2027, with no missing child drill since the rule began, it is overdue.
        var april = new DateOnly(2027, 4, 2);
        var overdue = InspectionRules.DrillGaps(DrillRules.Statuses([(SafetyDrillKind.FireDrill, new DateOnly(2027, 4, 1)), (SafetyDrillKind.FireDrill, new DateOnly(2027, 3, 1)), (SafetyDrillKind.FireDrill, new DateOnly(2027, 2, 1)), (SafetyDrillKind.FireDrill, new DateOnly(2027, 1, 4)), .. held], april, Provinces.Ontario), new DateOnly(2027, 3, 1), april);
        var gap = Assert.Single(overdue);
        Assert.Equal(SafetyDrillKind.MissingChildDrill, gap.Kind);
        Assert.StartsWith("Missing child drill: overdue; it was due by March 31, 2027", gap.Text);
    }

    [Fact]
    public void AChildStillPresentAtTheEndOfADay_WasNeverCheckedOut()
    {
        var maya = Guid.NewGuid();
        var leo = Guid.NewGuid();
        var zara = Guid.NewGuid();
        var room = Guid.NewGuid();
        var at = TimesheetRules.UtcOf(new DateOnly(2026, 12, 2), new TimeOnly(8, 0), Toronto);
        var mayaIn = new AttendanceRecord(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, at, at, maya, RoomId: room);
        var leoOut = new AttendanceRecord(Guid.NewGuid(), AttendanceKind.ChildCheckedOut, at.AddHours(9), at.AddHours(9), leo);
        var zaraIn = new AttendanceRecord(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, at, at, zara, RoomId: room);
        IReadOnlyList<AttendanceRecord> day =
        [
            mayaIn,
            new(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, at, at, leo, RoomId: room), leoOut,
            zaraIn, new(Guid.NewGuid(), AttendanceKind.Undone, at.AddMinutes(5), at.AddMinutes(5), UndoesEventId: zaraIn.Id),
            new(Guid.NewGuid(), AttendanceKind.ChildAbsent, at, at, Guid.NewGuid()),
        ];
        var gap = Assert.Single(InspectionRules.NeverCheckedOut(day));
        Assert.Equal((maya, room, at), (gap.ChildId, gap.Presence.RoomId, gap.Presence.SinceUtc));
        Assert.Equal("December 2, 2026: never checked out (last checked in or moved in Busy Bees at 8:00 AM).",
            InspectionRules.CheckOutText(new CheckOutGap(maya, "Maya Santos", new DateOnly(2026, 12, 2), "Busy Bees", at), Toronto));
    }

    [Fact]
    public void DocumentAndOccurrenceGaps_ReadPlainly()
    {
        Assert.Equal("Parent handbook, version 2: not signed by Ana Santos, Ben Santos.",
            InspectionRules.DocumentGapText(new DocumentGap(DocumentKind.ParentHandbook, 2, Guid.NewGuid(), "Maya Santos", null, ["Ana Santos", "Ben Santos"])));
        Assert.Equal("Program statement, version 1 (starts January 4, 2027): no guardian has an account to sign it.",
            InspectionRules.DocumentGapText(new DocumentGap(DocumentKind.ProgramStatement, 1, Guid.NewGuid(), "Leo Okafor", new DateOnly(2027, 1, 4), [])));
        Assert.Contains("s. 45", InspectionRules.DocumentMissingText(DocumentKind.ParentHandbook));
        Assert.Contains("s. 46", InspectionRules.DocumentMissingText(DocumentKind.ProgramStatement));

        var due = new OccurrenceCountdown(CountdownState.Overdue, DateTimeOffset.UtcNow, "Report to the ministry overdue by 2 h: it was due by now.");
        Assert.Equal("3 filing checklist items left. Report to the ministry overdue by 2 h: it was due by now.",
            InspectionRules.OccurrenceGapText(new OccurrenceGap(Guid.NewGuid(), "Fire", DateTimeOffset.UtcNow, 3, due)));
        Assert.Equal("1 filing checklist item left.",
            InspectionRules.OccurrenceGapText(new OccurrenceGap(Guid.NewGuid(), "Fire", DateTimeOffset.UtcNow, 1, due with { State = CountdownState.ReportedOnTime })));
    }
}
