using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Shared.Classroom;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 4: a Calgary classroom tablet's day. The naps educators log say when the
/// rest ratio applies, and who counts depends on the room's program.
/// </summary>
public class AlbertaClassroomStateTests
{
    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);
    private static readonly DateOnly Today = new(2027, 1, 12);

    // Alberta is UTC-6 all year.
    private static DateTimeOffset At(int hour, int minute = 0) => new(2027, 1, 12, hour + 6, minute, 0, TimeSpan.Zero);

    private static readonly ClassroomRoom Poplar = new(Guid.NewGuid(), "Poplar", AgeGroup.DayCare19MonthsTo2Years, 12, new RestPeriod(new TimeOnly(12, 30), 120));
    private static readonly ClassroomRoom Spruce = new(Guid.NewGuid(), "Spruce", AgeGroup.DayCare4YearsAndOlder, 50); // 5 staff, with Poplar 7
    private static readonly ClassroomRoom AfterSchool = new(Guid.NewGuid(), "After school", AgeGroup.OutOfSchoolCare, 30);
    private static readonly ClassroomStaff Grace = new(Guid.NewGuid(), "Grace Mensah", AdultKind.Employee, true);
    private static readonly ClassroomStaff Sam = new(Guid.NewGuid(), "Sam Rivera", AdultKind.Supervisor, true);
    private static readonly ClassroomStaff Pat = new(Guid.NewGuid(), "Pat Chow", AdultKind.DutyParent, false);

    private static readonly List<ClassroomChild> Twos = Enumerable.Range(1, 12)
        .Select(i => new ClassroomChild(Guid.NewGuid(), $"Child {i}", Poplar.Id, Today.AddMonths(-28), []))
        .ToList();

    private static ClassroomState NewState(IEnumerable<AttendanceRecord> events, IEnumerable<ClassroomRoom>? rooms = null, IEnumerable<ClassroomChild>? children = null) =>
        new(new ClassroomDay(
            Guid.NewGuid(), "Prairie Sky Calgary", Today, "America/Edmonton",
            new ProgramDay(new TimeOnly(6, 30), new TimeOnly(17, 30)),
            [.. rooms ?? [Poplar]], [.. children ?? Twos], [Grace, Sam, Pat], Alberta, Grace.Id, [.. events]));

    private static AttendanceRecord CheckIn(ClassroomChild child, ClassroomRoom room, DateTimeOffset at) =>
        new(Guid.NewGuid(), AttendanceKind.ChildCheckedIn, at, at, child.Id, null, room.Id);

    private static AttendanceRecord SignIn(ClassroomStaff staff, ClassroomRoom room, DateTimeOffset at) =>
        new(Guid.NewGuid(), AttendanceKind.StaffSignedIn, at, at, null, staff.Id, room.Id);

    private static ReportEntryRecord Nap(ClassroomChild child, DateTimeOffset from, DateTimeOffset? until = null, ReportEntryRecord? replaces = null) =>
        new(Guid.NewGuid(), child.Id, ReportEntryKind.Nap, until ?? from, until ?? from, replaces?.Id, StartedAtUtc: from, EndedAtUtc: until);

    private static IEnumerable<AttendanceRecord> TwelveTwosWithGrace() =>
        [SignIn(Grace, Poplar, At(8)), .. Twos.Select(c => CheckIn(c, Poplar, At(8, 30)))];

    [Fact]
    public void InTheRestPeriod_OneEducatorMayHaveTwelve_UntilAChildGetsUp()
    {
        var state = NewState(TwelveTwosWithGrace());
        Assert.Equal((RoomState.Over, false), Verdict(12, 29));
        Assert.Equal((RoomState.AtTheLimit, true), Verdict(12, 30));

        var nap = Nap(Twos[0], At(12, 40));
        state.AddReport(nap, At(12, 40));
        Assert.Equal((RoomState.AtTheLimit, true), Verdict(13, 0));

        // The tablet's own entry that ends the nap counts at once, before the store confirms it.
        state.AddReport(Nap(Twos[0], At(12, 40), At(13, 10), nap), At(13, 10));
        Assert.Equal((RoomState.Over, false), Verdict(13, 10));
        Assert.Contains(state.Verdict(Poplar, At(13, 10)).Findings, f => f.Message == "The rest ratio doesn't apply while 1 child is up.");

        // Down again for the rest of it.
        state.AddReport(Nap(Twos[0], At(13, 20)), At(13, 20));
        Assert.Equal((RoomState.AtTheLimit, true), Verdict(13, 20));
        Assert.Equal((RoomState.Over, false), Verdict(14, 30));

        (RoomState, bool) Verdict(int hour, int minute)
        {
            var verdict = state.Verdict(Poplar, At(hour, minute));
            return (verdict.State, verdict.IsReduced);
        }
    }

    [Fact]
    public void OutsideTheRestPeriod_ItTakesANapForEveryChildInTheRoom()
    {
        var state = NewState(TwelveTwosWithGrace());
        foreach (var child in Twos.Skip(1))
        {
            state.AddReport(Nap(child, At(10)), At(10));
        }
        Assert.False(state.Verdict(Poplar, At(10, 5)).IsReduced);

        state.AddReport(Nap(Twos[0], At(10, 10)), At(10, 10));
        var asleep = state.Verdict(Poplar, At(10, 10));
        Assert.Equal((RoomState.AtTheLimit, true, null), (asleep.State, asleep.IsReduced, asleep.ReducedUntil));
    }

    [Fact]
    public void InAnOntarioDay_NapsChangeNothing()
    {
        var bees = new ClassroomRoom(Guid.NewGuid(), "Busy Bees", AgeGroup.Toddler, 15);
        var toddlers = Enumerable.Range(1, 6).Select(i => new ClassroomChild(Guid.NewGuid(), $"Toddler {i}", bees.Id, Today.AddMonths(-24), [])).ToList();
        var state = new ClassroomState(new ClassroomDay(
            Guid.NewGuid(), "Sunrise", Today, "America/Toronto", new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), [bees], toddlers, [Grace],
            GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015), Grace.Id,
            [SignIn(Grace, bees, At(8)), .. toddlers.Select(c => CheckIn(c, bees, At(8)))]));
        foreach (var child in toddlers)
        {
            state.AddReport(Nap(child, At(10)), At(10));
        }

        var verdict = state.Verdict(bees, At(10, 30));
        Assert.Equal((RoomState.Over, false, 2), (verdict.State, verdict.IsReduced, verdict.StaffRequired));
    }

    [Fact]
    public void WhoCounts_DependsOnTheRoomsProgram()
    {
        // Day care needs seven full-time staff, so the supervisor doesn't count there; the
        // out-of-school room always counts them, and its two staff aren't part of the seven.
        var state = NewState([SignIn(Sam, AfterSchool, At(15))], [Poplar, Spruce, AfterSchool]);

        Assert.False(state.CountsIn(Poplar, Sam, At(15)));
        Assert.True(state.CountsIn(AfterSchool, Sam, At(15)));
        Assert.Equal(1, state.Verdict(AfterSchool, At(15)).CountingStaff);
        Assert.True(state.CountsIn(Poplar, Grace, At(15)));
        Assert.False(state.CountsIn(Poplar, Pat, At(15)));
        Assert.True(state.CountsIn(new ClassroomRoom(Guid.NewGuid(), "Foxes", AgeGroup.PreschoolCare3YearsAndOlder, 24), Pat, At(15)));

        // Without Spruce the centre's day care needs two.
        Assert.True(NewState([], [Poplar, AfterSchool]).CountsIn(Poplar, Sam, At(15)));
    }

    [Fact]
    public void SevenChildren_NeedASecondStaffMemberInTheBuilding_NotAParent()
    {
        var foxes = new ClassroomRoom(Guid.NewGuid(), "Foxes", AgeGroup.PreschoolCare3YearsAndOlder, 24);
        List<AttendanceRecord> Seven(ClassroomRoom room, params ClassroomStaff[] adults) =>
            [.. adults.Select(a => SignIn(a, room, At(9))), .. Twos.Take(7).Select(c => CheckIn(c, room, At(9)))];

        var withParent = NewState(Seven(Poplar, Grace, Pat), [Poplar, foxes]).Premises();
        Assert.Equal((RoomState.Over, 2, 1), (withParent.State, withParent.AdultsRequired, withParent.AdultsPresent));
        Assert.Equal(RoomState.Ok, NewState(Seven(Poplar, Grace, Sam), [Poplar, foxes]).Premises().State);

        // In preschool care the parent is one of the two, until a daycare child is in the building.
        var preschool = Seven(foxes, Grace, Pat);
        Assert.Equal((RoomState.Ok, 2), (NewState(preschool, [Poplar, foxes]).Premises().State, NewState(preschool, [Poplar, foxes]).Premises().AdultsPresent));
        Assert.Equal(RoomState.Over, NewState([.. preschool, CheckIn(Twos[7], Poplar, At(9))], [Poplar, foxes]).Premises().State);

        // Six children need one adult, whoever else is here.
        Assert.Null(NewState([SignIn(Grace, Poplar, At(9)), .. Twos.Take(6).Select(c => CheckIn(c, Poplar, At(9)))]).Premises().Finding);
    }

    [Fact]
    public void InfantsMixedWithTwos_AreABreach_OnceThreeInfantsAttendTheCentre()
    {
        var infants = Enumerable.Range(1, 3).Select(i => new ClassroomChild(Guid.NewGuid(), $"Infant {i}", null, Today.AddMonths(-15), [])).ToList();
        AttendanceRecord[] events = [SignIn(Grace, Poplar, At(9)), CheckIn(infants[0], Poplar, At(9)), CheckIn(Twos[0], Poplar, At(9)), CheckIn(Twos[1], Poplar, At(9))];

        var verdict = NewState(events, children: [.. Twos, .. infants]).Verdict(Poplar, At(10));
        Assert.Equal((RoomState.Over, AgeGroup.DayCare19MonthsTo2Years), (verdict.State, verdict.RuleApplied));
        Assert.StartsWith("Poplar has 1 infant in a group of mixed ages.", Assert.Single(verdict.Findings, f => f.IsBreach).Message);

        Assert.Equal(RoomState.Ok, NewState(events, children: [.. Twos, .. infants.Take(2)]).Verdict(Poplar, At(10)).State);
    }
}
