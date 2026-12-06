using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Inspection;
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
}
