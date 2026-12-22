using Alaga.Data.Entities;
using Alaga.Ratios;
using Alaga.Web.Safety;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 3.5, task 4: the drill log's checks, and where the required drills stand: a fire
/// drill each month (O. Reg. 137/15, s. 68(2)) and, from January 1, 2027, a missing child drill
/// at least every three months (s. 68.2(3), added by O. Reg. 197/26).
/// </summary>
public class DrillRulesTests
{
    private static readonly TimeZoneInfo Toronto = TimeZoneInfo.FindSystemTimeZoneById("America/Toronto");

    private static readonly DateTimeOffset Now = TimesheetRules.UtcOf(new DateOnly(2026, 12, 6), new TimeOnly(10, 0), Toronto);

    private static DrillInput Input(
        SafetyDrillKind? kind = SafetyDrillKind.FireDrill, DateOnly? day = null, TimeOnly? at = null, int? minutes = 2, int? seconds = 35,
        int? children = 24, int? staff = 5, string? notes = null) =>
        new(kind, day ?? new DateOnly(2026, 12, 3), at ?? new TimeOnly(10, 15), minutes, seconds, children, staff, notes);

    [Fact]
    public void ADrill_NeedsWhatAndWhen_InThePast_WithSensibleNumbers()
    {
        Assert.Empty(DrillRules.Check(Input(), Toronto, Now));
        Assert.Empty(DrillRules.Check(Input(SafetyDrillKind.FireAlarmTest, minutes: null, seconds: null, children: null, staff: null), Toronto, Now));
        Assert.Equal(["Choose what was held."], DrillRules.Check(Input(kind: null), Toronto, Now));
        Assert.Equal(["Say when it was held: the day and the time."], DrillRules.Check(Input() with { At = null }, Toronto, Now));
        Assert.Equal(["It can't have been held in the future."], DrillRules.Check(Input(day: new DateOnly(2026, 12, 6), at: new TimeOnly(10, 30)), Toronto, Now));
        Assert.Equal(["Give how long it took in minutes (up to 120) and seconds (up to 59)."], DrillRules.Check(Input(seconds: 60), Toronto, Now));
        Assert.Equal(["Give how many took part as a number."], DrillRules.Check(Input(children: -1), Toronto, Now));
        Assert.Equal(["Keep the notes to 1,000 characters."], DrillRules.Check(Input(notes: new string('x', 1001)), Toronto, Now));
    }

    [Fact]
    public void Durations_AreMinutesAndSeconds()
    {
        Assert.Equal(155, DrillRules.DurationOf(2, 35));
        Assert.Equal(45, DrillRules.DurationOf(null, 45));
        Assert.Null(DrillRules.DurationOf(null, null));
        Assert.Equal("2 min 35 s", DrillRules.Duration(155));
        Assert.Equal("2 min", DrillRules.Duration(120));
        Assert.Equal("45 s", DrillRules.Duration(45));
        Assert.True(DrillRules.IsDrill(SafetyDrillKind.MissingChildDrill));
        Assert.False(DrillRules.IsDrill(SafetyDrillKind.FireEquipmentTest));
    }

    [Fact]
    public void AFireDrill_IsDueEachMonth_AndMonthsWithoutOneAreListed()
    {
        var held = new List<(SafetyDrillKind, DateOnly)>
        {
            (SafetyDrillKind.FireDrill, new DateOnly(2026, 9, 15)),
            (SafetyDrillKind.FireDrill, new DateOnly(2026, 10, 10)),
            (SafetyDrillKind.FireAlarmTest, new DateOnly(2026, 11, 4)),
            (SafetyDrillKind.FireDrill, new DateOnly(2026, 12, 2)),
        };

        var statuses = DrillRules.Statuses(held, new DateOnly(2026, 12, 6), Provinces.Ontario);
        Assert.Equal(2, statuses.Count);
        Assert.Equal("Fire drill: done this month, December 2.", statuses[0].Text);
        Assert.Equal(DrillAlert.None, statuses[0].Alert);
        Assert.Equal(["November 2026"], statuses[0].Missed);
        Assert.Equal("O. Reg. 137/15, s. 68(2)", statuses[0].Source);
        // Before 2027, the missing child drill is only announced.
        Assert.Equal("Missing child drills are required from January 1, 2027, at least once every 3 months.", statuses[1].Text);
        Assert.Equal(DrillAlert.None, statuses[1].Alert);

        // Late in a month with none yet, it is due soon; earlier in the month it is just due.
        var late = DrillRules.Statuses(held.Take(3).ToList(), new DateOnly(2026, 12, 26), Provinces.Ontario)[0];
        Assert.Equal(("Fire drill: none yet in December 2026; due by December 31.", DrillAlert.DueSoon), (late.Text, late.Alert));
        Assert.Equal(["November 2026"], late.Missed);
        Assert.Equal(DrillAlert.None, DrillRules.Statuses(held.Take(3).ToList(), new DateOnly(2026, 12, 6), Provinces.Ontario)[0].Alert);
        // A centre with nothing recorded has no missed months to show.
        Assert.Empty(DrillRules.Statuses([], new DateOnly(2026, 12, 6), Provinces.Ontario)[0].Missed);
    }

    [Fact]
    public void AMissingChildDrill_IsDueWithinThreeMonths_FromJanuary2027()
    {
        var none = DrillRules.Statuses([], new DateOnly(2027, 2, 10), Provinces.Ontario)[1];
        Assert.Equal(("Missing child drill: due by March 31, 2027 (none recorded yet).", DrillAlert.None), (none.Text, none.Alert));
        Assert.Equal("O. Reg. 137/15, s. 68.2(3), from January 1, 2027", none.Source);
        Assert.Equal(DrillAlert.DueSoon, DrillRules.Statuses([], new DateOnly(2027, 3, 20), Provinces.Ontario)[1].Alert);

        var held = new List<(SafetyDrillKind, DateOnly)> { (SafetyDrillKind.MissingChildDrill, new DateOnly(2027, 1, 20)) };
        var due = DrillRules.Statuses(held, new DateOnly(2027, 3, 1), Provinces.Ontario)[1];
        Assert.Equal("Missing child drill: due by April 20, 2027 (last on January 20, 2027).", due.Text);
        var overdue = DrillRules.Statuses(held, new DateOnly(2027, 4, 25), Provinces.Ontario)[1];
        Assert.Equal(("Missing child drill: overdue; it was due by April 20, 2027 (last on January 20, 2027).", DrillAlert.Overdue), (overdue.Text, overdue.Alert));
    }
}
