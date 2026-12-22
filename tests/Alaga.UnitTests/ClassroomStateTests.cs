using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.2, task 5: the room state a classroom tablet works out from the day's events and its
/// own unconfirmed entries, with the ratio guard. Includes the 1.2 checklist's ratio items.
/// </summary>
public class ClassroomStateTests
{
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);
    private static readonly DateOnly Today = new(2026, 12, 4);

    // Toronto is UTC-5 on Dec 4.
    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 12, 4, hour + 5, minute, 0, TimeSpan.Zero);

    private static readonly ClassroomRoom BusyBees = new(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15);
    private static readonly ClassroomRoom TinySteps = new(Guid.NewGuid(), "Tiny Steps", AgeGroup.Infant, 10);
    private static readonly ClassroomStaff Grace = new(Guid.NewGuid(), "Grace Mensah", AdultKind.Employee, true);
    private static readonly ClassroomStaff Sam = new(Guid.NewGuid(), "Sam Rivera", AdultKind.Supervisor, true);

    private static readonly List<ClassroomChild> Toddlers = Enumerable.Range(1, 8)
        .Select(i => new ClassroomChild(Guid.NewGuid(), $"Toddler {i}", BusyBees.Id, new DateOnly(2025, 4, i), []))
        .ToList();

    private static readonly List<ClassroomChild> Infants = Enumerable.Range(1, 5)
        .Select(i => new ClassroomChild(Guid.NewGuid(), $"Infant {i}", TinySteps.Id, new DateOnly(2026, 6, i), []))
        .ToList();

    private static ClassroomState NewState(params AttendanceRecord[] events) =>
        new(new ClassroomDay(
            Guid.NewGuid(), "Sunrise Main Street", Today, "America/Toronto",
            new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)),
            [BusyBees, TinySteps], [.. Toddlers, .. Infants], [Grace, Sam],
            Ontario, Grace.Id, events));

    private static ClassroomEntry CheckIn(ClassroomChild child, ClassroomRoom room, DateTimeOffset at) =>
        new(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, at, ChildId: child.Id, RoomId: room.Id);

    private static ClassroomEntry SignIn(ClassroomStaff staff, ClassroomRoom room, DateTimeOffset at) =>
        new(Guid.NewGuid(), AttendanceKind.StaffSignedIn, at, StaffMemberId: staff.Id, RoomId: room.Id);

    private static AttendanceRecord Stored(ClassroomEntry entry) => entry.ToRecord(entry.OccurredAtUtc);

    [Fact]
    public void ToddlerRoomWithOneEducator_FiveChildrenAreFine_TheSixthIsOverRatio()
    {
        // 1.2 checklist: "In a toddler room with one educator, check in 5 children with no warning; the 6th triggers a ratio warning."
        var state = NewState(Stored(SignIn(Grace, BusyBees, At(9))));
        foreach (var toddler in Toddlers.Take(5))
        {
            state.Add(CheckIn(toddler, BusyBees, At(10)), At(10));
        }

        var five = state.Verdict(BusyBees, At(10, 5));
        Assert.NotEqual(RoomState.Over, five.State);
        Assert.DoesNotContain(five.Findings, f => f.IsBreach);
        Assert.Equal((5, 1, 1), (five.Children, five.CountingStaff, five.StaffRequired));
        Assert.Equal(RoomState.AtTheLimit, five.State);

        state.Add(CheckIn(Toddlers[5], BusyBees, At(10, 6)), At(10, 6));
        var six = state.Verdict(BusyBees, At(10, 7));
        Assert.Equal(RoomState.Over, six.State);
        var finding = Assert.Single(six.Findings, f => f.IsBreach);
        Assert.Equal("Busy Bees needs 2 staff for 6 children; 1 signed in.", finding.Message);
        Assert.False(six.IsReduced);
    }

    [Fact]
    public void At715InAProgramOpeningAt7_TheToddlerRoomMayUseTheReducedRatio_TheInfantRoomNever()
    {
        // 1.2 checklist: "Set the demo clock to 7:15 am in a program that opens at 7:00; the toddler
        // room allows the reduced two-thirds ratio, the infant room never does."
        var state = NewState(
            Stored(SignIn(Grace, BusyBees, At(7))),
            Stored(SignIn(Sam, TinySteps, At(7))));
        foreach (var toddler in Toddlers.Take(6))
        {
            state.Add(CheckIn(toddler, BusyBees, At(7, 10)), At(7, 10));
        }
        foreach (var infant in Infants.Take(4))
        {
            state.Add(CheckIn(infant, TinySteps, At(7, 10)), At(7, 10));
        }

        var toddlers = state.Verdict(BusyBees, At(7, 15));
        Assert.True(toddlers.IsReduced);
        Assert.Equal(new TimeOnly(8, 30), toddlers.ReducedUntil);
        Assert.NotEqual(RoomState.Over, toddlers.State);
        Assert.Equal(1, toddlers.StaffRequired);

        var infants = state.Verdict(TinySteps, At(7, 15));
        Assert.False(infants.IsReduced);
        Assert.Equal(RoomState.Over, infants.State);
        Assert.Equal(2, infants.StaffRequired);

        // At 8:30 the window has ended: six toddlers need two staff again.
        Assert.Equal(RoomState.Over, state.Verdict(BusyBees, At(8, 30)).State);
    }

    [Fact]
    public void AnEntryCountsAtOnce_ARefusedOneStopsCounting_AndASavedOneJoinsTheDay()
    {
        var state = NewState();
        var maya = Toddlers[0];
        var entry = state.Add(CheckIn(maya, BusyBees, At(9)), At(9));

        Assert.Equal(1, state.ChildrenPresentIn(BusyBees.Id));
        var row = Assert.Single(state.ChildrenFor(BusyBees.Id), r => r.Child.Id == maya.Id);
        Assert.Same(entry, row.Pending);
        Assert.True(row.IsPresent);

        ClassroomState.MarkRefused(entry, "That child isn't at this centre.");
        Assert.Equal(0, state.ChildrenPresentIn(BusyBees.Id));
        Assert.Empty(state.ToSend);
        state.Dismiss(entry);
        Assert.Empty(state.Pending);

        var again = state.Add(CheckIn(maya, BusyBees, At(9, 1)), At(9, 1));
        state.MarkSaved(again, At(9, 1));
        Assert.Empty(state.Pending);
        Assert.Equal(again.Id, Assert.Single(state.Day.Events).Id);
        Assert.Equal(1, state.ChildrenPresentIn(BusyBees.Id));
    }

    [Fact]
    public void AFreshDayFromTheStore_KeepsEntriesItDoesntHoldYet()
    {
        var state = NewState();
        var first = state.Add(CheckIn(Toddlers[0], BusyBees, At(9)), At(9));
        var second = state.Add(CheckIn(Toddlers[1], BusyBees, At(9)), At(9));
        var otherTablet = CheckIn(Toddlers[2], BusyBees, At(9, 2));

        state.Replace(state.Day with { Events = [Stored(first.Entry!), Stored(otherTablet)] });

        Assert.Equal([second], state.Pending);
        Assert.Equal(3, state.ChildrenPresentIn(BusyBees.Id));
    }

    [Fact]
    public void ADayLoadedBeforeAnEntryWasSaved_DoesntUndoIt_UntilALaterLoadHoldsIt()
    {
        // The full browser suite found this: a reload starts, the educator checks a child in and the
        // store confirms it, then the reload comes back with the day as it was before. The child
        // must stay checked in, or a photo, incident or dose taken at once is refused.
        var state = NewState();
        var maya = Toddlers[0];
        var report = new ReportEntryRecord(Guid.NewGuid(), maya.Id, ReportEntryKind.Note, At(9, 1), At(9, 1), Text: "Painting");
        var before = state.Day;
        var loadStarted = state.LoadStarting();
        var checkIn = state.Add(CheckIn(maya, BusyBees, At(9)), At(9));
        state.MarkSaved(checkIn, At(9));
        var note = state.AddReport(report, At(9, 1));
        state.MarkSaved(note, At(9, 1));

        state.Replace(before, loadStarted);
        Assert.True(state.ReportIsOpen(maya.Id));
        Assert.Equal(1, state.ChildrenPresentIn(BusyBees.Id));
        Assert.Equal(report.Id, Assert.Single(state.ReportFor(maya.Id)).Id);
        Assert.Empty(state.Pending);

        // A load that started after the saves holds them; one that doesn't (none should) drops them.
        var later = state.LoadStarting();
        state.Replace(before with { Events = [Stored(checkIn.Entry!)] }, later);
        Assert.True(state.ReportIsOpen(maya.Id));
        Assert.Empty(state.ReportFor(maya.Id));
        Assert.Single(state.Day.Events);
    }

    [Fact]
    public void MarkingSeveralAbsent_AndMovingAChild_UpdateBothRooms()
    {
        // 1.2 checklist: "Mark 5 children absent at once" and "Move a child to another room; both rooms' counts update."
        var state = NewState();
        foreach (var toddler in Toddlers.Take(5))
        {
            state.Add(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildAbsent, At(8), ChildId: toddler.Id, Note: "Flu"), At(8));
        }
        state.Add(CheckIn(Toddlers[5], BusyBees, At(8, 10)), At(8, 10));
        state.Add(CheckIn(Toddlers[6], BusyBees, At(8, 10)), At(8, 10));

        var rows = state.ChildrenFor(BusyBees.Id);
        Assert.Equal(5, rows.Count(r => r.Presence?.Status == ChildStatus.Absent));
        Assert.Equal(2, state.ChildrenPresentIn(BusyBees.Id));

        state.Add(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.ChildMoved, At(9), ChildId: Toddlers[6].Id, RoomId: TinySteps.Id), At(9));

        Assert.Equal(1, state.ChildrenPresentIn(BusyBees.Id));
        Assert.Equal(1, state.ChildrenPresentIn(TinySteps.Id));
        // The moved child shows in the room they're in, and still in their own room's list.
        Assert.Contains(state.ChildrenFor(TinySteps.Id), r => r.Child.Id == Toddlers[6].Id && r.IsPresent);
        Assert.Contains(state.ChildrenFor(BusyBees.Id), r => r.Child.Id == Toddlers[6].Id && r.Presence!.RoomId == TinySteps.Id);
        // A 20-month-old in the infant room is past the infant age range: the guard applies the mixed-age rule.
        Assert.Equal(1, state.Verdict(TinySteps, At(9, 1)).Children);
    }

    [Fact]
    public void MinutesSignedIn_AddsEachStretchUpToNow()
    {
        var state = NewState(
            Stored(SignIn(Grace, BusyBees, At(7))),
            Stored(new ClassroomEntry(Guid.NewGuid(), AttendanceKind.StaffSignedOut, At(9), StaffMemberId: Grace.Id)),
            Stored(SignIn(Grace, BusyBees, At(13))),
            // Moving to another room doesn't restart the clock.
            Stored(SignIn(Grace, TinySteps, At(14))));

        Assert.Equal(120 + 90, state.MinutesSignedIn(Grace.Id, At(14, 30)));
        Assert.Equal(0, state.MinutesSignedIn(Sam.Id, At(14, 30)));
        Assert.Equal(TinySteps.Id, state.RoomOf(Grace.Id));
    }

    [Fact]
    public void TheSupervisor_StopsCountingAfterHalfTheDay_WhenTheCentreNeedsFiveOrSixFullTimeStaff()
    {
        // Busy Bees (15 toddlers at 1:5) needs 3 and Tiny Steps (10 infants at 3:10) needs 3: 6 in all.
        // Open 7:00 to 18:00 is 660 minutes, so the supervisor counts for less than 330 of them (R4).
        var state = NewState(Stored(SignIn(Sam, BusyBees, At(7))));

        Assert.True(state.SupervisorCounts(Sam.Id, BusyBees, At(12, 29)));
        Assert.False(state.SupervisorCounts(Sam.Id, BusyBees, At(12, 30)));
        Assert.True(state.CountsIn(BusyBees, Sam, At(12, 29)));
        Assert.False(state.CountsIn(BusyBees, Sam, At(12, 30)));

        state.Add(CheckIn(Toddlers[0], BusyBees, At(12, 40)), At(12, 40));
        var verdict = state.Verdict(BusyBees, At(12, 45));
        Assert.Equal(0, verdict.CountingStaff);
        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Contains(verdict.Findings, f => f.Message == "The supervisor doesn't count toward the ratio right now.");
    }

    [Fact]
    public void FourInfantsWithOneAdultOnThePremises_BreakTheMinimumAdults()
    {
        var state = NewState(Stored(SignIn(Grace, TinySteps, At(9))));
        foreach (var infant in Infants.Take(3))
        {
            state.Add(CheckIn(infant, TinySteps, At(9)), At(9));
        }
        Assert.Null(state.Premises().Finding);

        state.Add(CheckIn(Infants[3], TinySteps, At(9)), At(9));
        var premises = state.Premises();
        Assert.Equal(RoomState.Over, premises.State);
        Assert.Equal("The centre needs at least 2 adults on the premises for 4 children; 1 is here.", premises.Finding!.Message);
    }

    [Theory]
    [InlineData("2025-01-15", "2025-02-14", 0)]
    [InlineData("2025-01-15", "2025-02-15", 1)]
    [InlineData("2025-01-31", "2025-02-28", 1)] // Born on the 31st: a short month's last day is the birthday.
    [InlineData("2025-01-31", "2025-03-30", 1)]
    [InlineData("2025-01-31", "2025-03-31", 2)]
    [InlineData("2024-02-29", "2026-02-28", 24)]
    [InlineData("2027-01-01", "2026-12-04", 0)] // Not born yet: never negative.
    public void AgeInMonths_CountsWholeMonths(string born, string on, int months) =>
        Assert.Equal(months, ClassroomState.AgeInMonths(DateOnly.Parse(born), DateOnly.Parse(on)));

    [Fact]
    public void AnEntry_ShowsAsLateAfterThreeSeconds_OrAsSoonAsSendingFails()
    {
        var state = NewState();
        var entry = state.Add(CheckIn(Toddlers[0], BusyBees, At(9)), At(9));

        Assert.False(entry.IsLate(At(9).AddSeconds(2.9)));
        Assert.True(entry.IsLate(At(9).AddSeconds(3)));

        var other = state.Add(CheckIn(Toddlers[1], BusyBees, At(9)), At(9));
        ClassroomState.MarkWaiting(other);
        Assert.True(other.IsLate(At(9)));
        ClassroomState.MarkSaving(other);
        Assert.Equal(EntryStatus.Saving, other.Status);
    }

    private static ReportEntryRecord Note(ClassroomChild child, string text, DateTimeOffset at, Guid? replaces = null) =>
        new(Guid.NewGuid(), child.Id, ReportEntryKind.Note, at, at, replaces, Text: text);

    [Fact]
    public void AReport_OpensWithACheckIn_AndNotWithOneUndone()
    {
        var checkIn = Stored(CheckIn(Toddlers[0], BusyBees, At(8)));
        var undone = new AttendanceRecord(Guid.NewGuid(), AttendanceKind.Undone, At(8, 1), At(8, 1), Toddlers[1].Id, UndoesEventId: Guid.Empty);
        var secondCheckIn = Stored(CheckIn(Toddlers[1], BusyBees, At(8)));
        var state = NewState(checkIn, secondCheckIn, undone with { UndoesEventId = secondCheckIn.Id });

        Assert.True(state.ReportIsOpen(Toddlers[0].Id));
        Assert.False(state.ReportIsOpen(Toddlers[1].Id));
        Assert.False(state.ReportIsOpen(Toddlers[2].Id));

        // A check-in the tablet hasn't sent yet opens the report too.
        state.Add(CheckIn(Toddlers[2], BusyBees, At(9)), At(9));
        Assert.True(state.ReportIsOpen(Toddlers[2].Id));
    }

    [Fact]
    public void AChildsReport_CountsTheTabletsOwnEntries_AfterStoredOnes_AndTheirCorrections()
    {
        var maya = Toddlers[0];
        var stored = Note(maya, "Stored", At(10));
        var state = NewState(Stored(CheckIn(maya, BusyBees, At(8))));
        state.Replace(state.Day with { Reports = [stored, Note(Toddlers[1], "Someone else", At(10))] });

        var own = state.AddReport(Note(maya, "Own", At(10)), At(10));
        var change = state.AddReport(Note(maya, "Stored, changed", At(10, 5), replaces: stored.Id), At(10, 5));
        Assert.Equal(["Stored, changed", "Own"], state.ReportFor(maya.Id).Select(e => e.Text));
        Assert.Same(own, state.PendingReport(own.Id));
        Assert.Null(state.PendingReport(stored.Id));

        // Confirmed, the entry joins the day's report entries; a fresh day from the store that holds it ends the wait.
        state.MarkSaved(own, At(10, 6));
        Assert.Contains(state.Day.ReportEntries, e => e.Id == own.Id && e.ReceivedAtUtc == At(10, 6));
        state.Replace(state.Day with { Reports = [.. state.Day.ReportEntries, change.Report! with { ReceivedAtUtc = At(10, 7) }] });
        Assert.Empty(state.Pending);
        Assert.Equal(["Stored, changed", "Own"], state.ReportFor(maya.Id).Select(e => e.Text));
    }

    [Fact]
    public void ARefusedReportEntry_LeavesTheReport()
    {
        var maya = Toddlers[0];
        var state = NewState(Stored(CheckIn(maya, BusyBees, At(8))));
        var entry = state.AddReport(Note(maya, "Refused", At(10)), At(10));
        ClassroomState.MarkRefused(entry, "No.");
        Assert.Empty(state.ReportFor(maya.Id));
        Assert.Equal(entry.Id, Assert.Single(state.Pending).Id);
    }

    [Fact]
    public void ALocalTime_IsTheCentresDay_AndATimeTheClocksSkipMovesOnAnHour()
    {
        var state = NewState();
        Assert.Equal(At(12, 45), state.ToUtc(new TimeOnly(12, 45)));

        // March 8, 2026: Toronto's clocks went from 2:00 to 3:00, so 2:30 didn't happen.
        var spring = new ClassroomState(state.Day with { Date = new DateOnly(2026, 3, 8) });
        Assert.Equal(new DateTimeOffset(2026, 3, 8, 7, 30, 0, TimeSpan.Zero), spring.ToUtc(new TimeOnly(2, 30)));
    }

    [Theory]
    [InlineData(8, 0, "Breakfast")]
    [InlineData(10, 0, "MorningSnack")]
    [InlineData(12, 0, "Lunch")]
    [InlineData(15, 0, "AfternoonSnack")]
    [InlineData(17, 0, "Dinner")]
    public void WithNoMenu_ANewMealStartsOnTheMealOfTheHour(int hour, int minute, string meal)
    {
        Assert.Equal(Enum.Parse<MealKind>(meal), NewState().MealAt(At(hour, minute)));
    }

    [Theory]
    [InlineData(8, 0, "Lunch")]
    [InlineData(11, 0, "Lunch")]
    [InlineData(13, 29, "Lunch")]
    [InlineData(13, 30, "AfternoonSnack")]
    [InlineData(18, 0, "AfternoonSnack")]
    public void WithAMenu_ANewMealStartsOnTheLatestMenuMealUnderWay(int hour, int minute, string meal)
    {
        var state = new ClassroomState(NewState().Day with
        {
            Menu = [new MenuMeal(MealKind.Lunch, "Chicken, rice and peas"), new MenuMeal(MealKind.AfternoonSnack, "Apple slices")],
        });

        Assert.Equal(Enum.Parse<MealKind>(meal), state.MealAt(At(hour, minute)));
        Assert.Equal("Chicken, rice and peas", state.MenuFood(MealKind.Lunch));
        Assert.Null(state.MenuFood(MealKind.Breakfast));
    }

    [Fact]
    public void TheDevicesQueue_ComesBackInOrder_WaitingToBeSent_WithoutEntriesTheDayAlreadyHolds()
    {
        // Milestone 1.7, task 4: entries kept on the device when the app stopped.
        var sent = CheckIn(Toddlers[0], BusyBees, At(9));
        var state = NewState(Stored(SignIn(Grace, BusyBees, At(8))), Stored(sent));
        var note = Note(Toddlers[0], "Ate well", At(9, 30));
        var later = CheckIn(Toddlers[1], BusyBees, At(9, 45));
        state.Add(CheckIn(Toddlers[2], BusyBees, At(10)), At(10));

        var restored = state.Restore([new(At(9), sent), new(At(9, 30), Report: note), new(At(9, 45), later), new(At(9, 45), later)]);

        Assert.Equal(2, restored);
        Assert.Equal([Toddlers[2].Id, note.Id, Toddlers[1].Id], state.ToSend.Select(p => p.Entry?.ChildId ?? p.Report!.Id));
        Assert.All(state.ToSend.Skip(1), p => Assert.Equal(EntryStatus.Waiting, p.Status));
        Assert.Equal(At(9, 30), state.ToSend.ElementAt(1).AddedAtUtc);
        // They count as soon as they are back.
        Assert.Equal(3, state.ChildrenPresentIn(BusyBees.Id));
        Assert.Equal(["Ate well"], state.ReportFor(Toddlers[0].Id).Select(e => e.Text));
        // And they go back to the device as they stand.
        Assert.Equal(
            [(At(10), (Guid?)Toddlers[2].Id, (Guid?)null), (At(9, 30), null, note.Id), (At(9, 45), Toddlers[1].Id, null)],
            state.Queue.Select(q => (q.AddedAtUtc, q.Entry?.ChildId, q.Report?.Id)));
    }

    [Fact]
    public void AnEntryKeptFromAnEarlierDay_IsSentButDoesntCountToday()
    {
        // A tablet left offline overnight: yesterday's check-in mustn't put the child in today's room.
        var yesterday = At(16).AddDays(-1);
        var state = NewState();
        state.Restore([new(yesterday, CheckIn(Toddlers[0], BusyBees, yesterday)), new(yesterday, Report: Note(Toddlers[0], "Napped", yesterday))]);

        Assert.Equal(2, state.ToSend.Count());
        Assert.Equal(0, state.ChildrenPresentIn(BusyBees.Id));
        Assert.Empty(state.ReportFor(Toddlers[0].Id));
        Assert.False(state.ReportIsOpen(Toddlers[0].Id));

        // Once the server has it, it doesn't join today's events either.
        state.MarkSaved(state.ToSend.First(), At(8));
        Assert.Empty(state.Day.Events);
        Assert.True(state.IsBeforeTheDay(yesterday));
        Assert.False(state.IsBeforeTheDay(At(0)));
    }

    [Fact]
    public void IsToday_IsTheCentresDate_NotUtcs()
    {
        var state = NewState();
        Assert.True(state.IsToday(At(0)));
        // 11:30 PM in Toronto is already Dec 5 in UTC.
        Assert.True(state.IsToday(At(0).AddHours(23.5)));
        Assert.False(state.IsToday(At(0).AddMinutes(-1)));
        Assert.False(state.IsToday(At(0).AddDays(1)));
    }
}
