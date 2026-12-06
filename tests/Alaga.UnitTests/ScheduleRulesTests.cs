using Alaga.Data.Entities;
using Alaga.Web.Schedule;

namespace Alaga.UnitTests;

/// <summary>Milestone 3.4, task 2: what a shift to plan needs, and how hours add up.</summary>
public class ScheduleRulesTests
{
    // Monday, December 7, 2026.
    private static readonly DateOnly Today = new(2026, 12, 7);

    private static readonly StaffMember Grace = new()
    {
        Id = Guid.NewGuid(), FullName = "Grace Mensah", Kind = StaffKind.Supervisor, StartDate = new DateOnly(2024, 1, 8), EndDate = new DateOnly(2026, 12, 31),
    };

    private static ShiftInput Shift(DateOnly? day, string? starts = "07:00", string? ends = "15:00", int? breakMinutes = 30) =>
        new(Grace.Id, day, null, starts is null ? null : TimeOnly.Parse(starts), ends is null ? null : TimeOnly.Parse(ends), breakMinutes);

    [Fact]
    public void AShift_NeedsWho_AWeekdayFromToday_AndTimesWithABreakShorterThanTheShift()
    {
        Assert.Equal(["Choose who works.", "Choose the day.", "Enter when the shift starts and ends."],
            ScheduleRules.Check(Shift(null, null, null), null, [], Today));
        Assert.Equal(["That day has passed: plan from today on."], ScheduleRules.Check(Shift(Today.AddDays(-1)), Grace, [], Today));
        Assert.Equal(["Choose a weekday."], ScheduleRules.Check(Shift(Today.AddDays(5)), Grace, [], Today));
        Assert.Equal(["Grace Mensah doesn't work here on Monday, January 4."], ScheduleRules.Check(Shift(new DateOnly(2027, 1, 4)), Grace, [], Today));
        Assert.Equal(["The shift must start before it ends."], ScheduleRules.Check(Shift(Today, "15:00", "07:00"), Grace, [], Today));
        Assert.Equal(["The break must be 0 or more minutes, and shorter than the shift."], ScheduleRules.Check(Shift(Today, "07:00", "08:00", 60), Grace, [], Today));
        Assert.Equal(["The break must be 0 or more minutes, and shorter than the shift."], ScheduleRules.Check(Shift(Today, breakMinutes: -5), Grace, [], Today));
        Assert.Empty(ScheduleRules.Check(Shift(Today), Grace, [], Today));
    }

    [Fact]
    public void AShift_CantOverlapAnotherOfTheSamePerson_ButCanFollowIt()
    {
        var morning = new ShiftRow(Guid.NewGuid(), Grace.Id, null, null, Today, new TimeOnly(7, 0), new TimeOnly(11, 0), 0);
        Assert.Equal(["Grace Mensah already works 7:00 AM to 11:00 AM that day."], ScheduleRules.Check(Shift(Today, "10:30", "15:00", 0), Grace, [morning], Today));
        Assert.Empty(ScheduleRules.Check(Shift(Today, "11:00", "15:00", 0), Grace, [morning], Today));
    }

    [Fact]
    public void Hours_AreTheShiftLessItsBreak()
    {
        var shift = new ShiftRow(Guid.NewGuid(), Grace.Id, Guid.NewGuid(), "Busy Bees", Today, new TimeOnly(7, 0), new TimeOnly(15, 0), 30);
        Assert.Equal(450, shift.Minutes);
        Assert.Equal("Busy Bees, 7:00 AM to 3:00 PM, 30 min break", shift.Text);
        Assert.Equal("No room, 9:00 AM to 1:00 PM", (shift with { RoomName = null, StartsAt = new TimeOnly(9, 0), EndsAt = new TimeOnly(13, 0), BreakMinutes = 0 }).Text);
        Assert.Equal("7 h 30 min", ScheduleRules.Hours(450));
        Assert.Equal("37 h 30 min", ScheduleRules.Hours(5 * 450));
        Assert.Equal("8 h", ScheduleRules.Hours(480));
        Assert.Equal("0 h", ScheduleRules.Hours(0));
    }
}
