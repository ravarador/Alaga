using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 1.2, task 2: the ratio guard against docs/design/ratio-spec.md. Examples 1 to 18 are
/// the spec's section 4, one test each, named by number; the rest are edge cases of each rule.
/// The rules come from the 2015 Ontario pack as the migration stores it.
/// </summary>
public class RatioGuardTests
{
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);

    /// <summary>A centre open 7:00 to 18:00: 11 hours, a long program.</summary>
    private static readonly ProgramDay LongDay = new(new TimeOnly(7, 0), new TimeOnly(18, 0));

    private static readonly TimeOnly Eleven = new(11, 0);

    private static IReadOnlyList<ChildInRoom> Children(int count, int ageMonths) =>
        Enumerable.Range(1, count).Select(i => new ChildInRoom($"Child {i}", ageMonths)).ToList();

    private static IReadOnlyList<AdultInRoom> Educators(int count) =>
        Enumerable.Range(1, count).Select(i => new AdultInRoom($"Educator {i}", AdultKind.Employee, IsQualified: true)).ToList();

    private static RoomNow Toddlers(int children, int educators, TimeOnly at, ProgramDay? day = null, bool outdoors = false) =>
        new("Toddler room", AgeGroup.Toddler, 15, Children(children, 24), Educators(educators), at, day ?? LongDay, IsOutdoors: outdoors);

    private static RoomVerdict Check(RoomNow room) => RatioGuard.Check(room, Ontario);

    private static Finding Breach(RoomVerdict verdict, string rule) => Assert.Single(verdict.Findings, f => f.IsBreach && f.Rule == rule);

    // ---- The spec's examples ----

    [Fact]
    public void Example01_ToddlerRoom_OneEducatorFiveChildren_IsAtTheLimit()
    {
        var verdict = Check(Toddlers(5, 1, Eleven));

        Assert.Equal(RoomState.AtTheLimit, verdict.State);
        Assert.Equal((1, 1), (verdict.StaffRequired, verdict.CountingStaff));
        Assert.DoesNotContain(verdict.Findings, f => f.IsBreach);
        Assert.False(verdict.IsReduced);
    }

    [Fact]
    public void Example02_SixthChild_IsOver_NeedsTwoStaff()
    {
        var verdict = Check(Toddlers(6, 1, Eleven));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal(2, verdict.StaffRequired);
        Assert.Equal(
            "Toddler room needs 2 staff for 6 children; 1 signed in. O. Reg. 137/15, s. 8(1) and Schedule 1.",
            Breach(verdict, "R1").Text);
    }

    [Fact]
    public void Example03_EightToddlersAt715_IsReducedUntil830()
    {
        var verdict = Check(Toddlers(8, 1, new TimeOnly(7, 15)));

        Assert.NotEqual(RoomState.Over, verdict.State);
        Assert.True(verdict.IsReduced);
        Assert.Equal(new TimeOnly(8, 30), verdict.ReducedUntil);
        Assert.Equal(1, verdict.StaffRequired);
    }

    [Fact]
    public void Example04_EightToddlersAt831_IsOver()
    {
        var verdict = Check(Toddlers(8, 1, new TimeOnly(8, 31)));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.False(verdict.IsReduced);
        Assert.Equal(2, verdict.StaffRequired);
        Breach(verdict, "R1");
    }

    [Fact]
    public void Example05_InfantsAreNeverReduced()
    {
        var room = new RoomNow("Infant room", AgeGroup.Infant, 10, Children(4, 10), Educators(1), new TimeOnly(7, 15), LongDay);

        var verdict = Check(room);

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.False(verdict.IsReduced);
        Assert.Equal(2, verdict.StaffRequired);
        Breach(verdict, "R1");
        Assert.Contains(verdict.Findings, f => f is { Rule: "R5", IsBreach: false, Message: "An infant group never runs at a reduced ratio." });
    }

    [Fact]
    public void Example06_NeverReducedOutdoors()
    {
        var verdict = Check(Toddlers(8, 1, new TimeOnly(7, 15), outdoors: true));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.False(verdict.IsReduced);
        Assert.Contains(verdict.Findings, f => f is { Rule: "R5", IsBreach: false, Message: "No group runs at a reduced ratio outdoors." });
    }

    [Fact]
    public void Example07_Preschool17Enrolled_OneQualified_NeedsTwo()
    {
        var check = RatioGuard.CheckQualified("Preschool room", Ontario.For(AgeGroup.Preschool), enrolled: 17, qualifiedEmployed: 1);

        Assert.False(check.IsMet);
        Assert.Equal((3, 2), (check.StaffRequired, check.QualifiedRequired));
        Assert.Equal(
            "Preschool room needs 2 qualified staff for 17 children enrolled; 1 assigned. O. Reg. 137/15, Schedule 1.",
            check.Finding?.Text);
    }

    [Fact]
    public void Example08_Preschool16Enrolled_OneQualified_IsEnough()
    {
        var check = RatioGuard.CheckQualified("Preschool room", Ontario.For(AgeGroup.Preschool), enrolled: 16, qualifiedEmployed: 1);

        Assert.True(check.IsMet);
        Assert.Equal((2, 1), (check.StaffRequired, check.QualifiedRequired));
        Assert.Null(check.Finding);
    }

    [Fact]
    public void Example09_TheVolunteerDoesNotCount()
    {
        var adults = new[] { new AdultInRoom("Ana", AdultKind.Employee), new AdultInRoom("Ben", AdultKind.Volunteer) };
        var room = Toddlers(6, 0, Eleven) with { Adults = adults };

        var verdict = Check(room);

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal((2, 1), (verdict.StaffRequired, verdict.CountingStaff));
        Breach(verdict, "R1");
        Assert.Contains(verdict.Findings, f => f is { Rule: "R3", IsBreach: false, Message: "1 volunteer signed in doesn't count toward the ratio." });
    }

    [Fact]
    public void Example10_SevenInfantsThreeEducators_IsOk()
    {
        var room = new RoomNow("Infant room", AgeGroup.Infant, 10, Children(7, 10), Educators(3), Eleven, LongDay);

        var verdict = Check(room);

        Assert.Equal(RoomState.Ok, verdict.State);
        Assert.Equal(3, verdict.StaffRequired);
        Assert.Empty(verdict.Findings);
    }

    private static RoomNow MixedToddlerRoom(int infants, string? approval) =>
        new("Toddler room", AgeGroup.Toddler, 13,
            [.. Children(13 - infants, 24), .. Children(infants, 12)], Educators(3), Eleven, LongDay,
            MixedAgeApproval: approval);

    [Fact]
    public void Example11_WithApproval_ThreeInfantsOfThirteen_IsOkAsToddlers()
    {
        var verdict = Check(MixedToddlerRoom(3, "Approval TR-2026-14"));

        Assert.Equal(RoomState.Ok, verdict.State);
        Assert.Equal(AgeGroup.Toddler, verdict.RuleApplied);
        Assert.Equal((3, 15), (verdict.StaffRequired, verdict.MaxGroupSize));
        Assert.Empty(verdict.Findings);
    }

    [Fact]
    public void Example12_WithoutApproval_InfantsInAToddlerRoom_IsOver()
    {
        var verdict = Check(MixedToddlerRoom(3, approval: null));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal(
            "Toddler room has 3 children younger than a toddler group. A toddler group may include younger children only with the Ministry director's approval; until then infant rules apply to the whole room. O. Reg. 137/15, s. 7(2) and s. 8(2) and (3).",
            Breach(verdict, "R8").Text);
    }

    [Fact]
    public void Example13_WithApproval_FourInfantsOfThirteen_InfantRulesForTheWholeRoom()
    {
        var verdict = Check(MixedToddlerRoom(4, "Approval TR-2026-14"));

        Assert.Equal(AgeGroup.Infant, verdict.RuleApplied);
        Assert.Equal((4, 10), (verdict.StaffRequired, verdict.MaxGroupSize));
        Assert.Equal(RoomState.Over, verdict.State);
        Breach(verdict, "R1");
        Breach(verdict, "R2");
        Assert.Contains(verdict.Findings, f => f is { Rule: "R8", IsBreach: false });
    }

    [Fact]
    public void Example14_ThreeChildrenOneAdult_IsOk()
    {
        var verdict = RatioGuard.CheckPremises(infants: 0, otherChildren: 3, adultsPresent: 1, Ontario);

        Assert.Equal(RoomState.Ok, verdict.State);
        Assert.Equal(1, verdict.AdultsRequired);
        Assert.Null(verdict.Finding);
    }

    [Fact]
    public void Example15_SixChildrenOneAdult_NeedsTwoAdults()
    {
        var verdict = RatioGuard.CheckPremises(infants: 0, otherChildren: 6, adultsPresent: 1, Ontario);

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal(2, verdict.AdultsRequired);
        Assert.Equal(
            "The centre needs at least 2 adults on the premises for 6 children; 1 is here. O. Reg. 137/15, s. 8(6).",
            verdict.Finding?.Text);
    }

    [Fact]
    public void Example16_JuniorSchoolAge21ChildrenAt715_IsOver_GroupMaximumAndNeverReduced()
    {
        var room = new RoomNow("Junior room", AgeGroup.JuniorSchoolAge, 20, Children(21, 110), Educators(1), new TimeOnly(7, 15), LongDay);

        var verdict = Check(room);

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.False(verdict.IsReduced);
        Assert.Equal(
            "Junior room has 21 children; a junior school age group may have at most 20. O. Reg. 137/15, s. 8(1) and Schedule 1.",
            Breach(verdict, "R2").Text);
        Breach(verdict, "R1");
        Assert.Contains(verdict.Findings, f => f is { Rule: "R5", IsBreach: false, Message: "A junior school age group never runs at a reduced ratio." });
    }

    /// <summary>A five-hour program opening at noon: under six hours, so 30-minute windows.</summary>
    private static readonly ProgramDay ShortDay = new(new TimeOnly(12, 0), new TimeOnly(17, 0));

    [Fact]
    public void Example17_ShortProgram_ReducedForTheFirst30Minutes()
    {
        var verdict = Check(Toddlers(8, 1, new TimeOnly(12, 20), ShortDay));

        Assert.NotEqual(RoomState.Over, verdict.State);
        Assert.True(verdict.IsReduced);
        Assert.Equal(new TimeOnly(12, 30), verdict.ReducedUntil);
    }

    [Fact]
    public void Example18_ShortProgram_At1231_IsOver()
    {
        var verdict = Check(Toddlers(8, 1, new TimeOnly(12, 31), ShortDay));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.False(verdict.IsReduced);
        Breach(verdict, "R1");
    }

    // ---- R1 ----

    // The manual's quick reference: infants 1 to 3 need 1 staff, 4 to 6 need 2, 7 to 10 need 3.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(3, 1)]
    [InlineData(4, 2)]
    [InlineData(6, 2)]
    [InlineData(7, 3)]
    [InlineData(10, 3)]
    public void StaffRequired_Infants_MatchTheManualsQuickReference(int infants, int staff) =>
        Assert.Equal(staff, RatioGuard.StaffRequired(infants, 3, 10));

    [Fact]
    public void ChildrenWithNoStaff_IsOver()
    {
        var verdict = Check(Toddlers(1, 0, Eleven));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal("Toddler room needs 1 staff for 1 child; 0 signed in.", Breach(verdict, "R1").Message);
    }

    [Fact]
    public void FourToddlersOneEducator_IsOk()
    {
        Assert.Equal(RoomState.Ok, Check(Toddlers(4, 1, Eleven)).State);
    }

    // ---- R2 ----

    [Fact]
    public void FullToddlerRoom_IsAtTheLimit_AndOneMoreIsOver()
    {
        Assert.Equal(RoomState.AtTheLimit, Check(Toddlers(15, 3, Eleven)).State);
        var over = Check(Toddlers(16, 4, Eleven));
        Assert.Equal(RoomState.Over, over.State);
        Breach(over, "R2");
        Assert.DoesNotContain(over.Findings, f => f.Rule == "R1");
    }

    // ---- R3 ----

    [Fact]
    public void ChildrenLeftWithOnlyAVolunteer_IsABreachOfSection11()
    {
        var room = Toddlers(2, 0, Eleven) with { Adults = [new AdultInRoom("Ben", AdultKind.Volunteer)] };

        var verdict = Check(room);

        Assert.Equal("Children are left with only a volunteer or a student who isn't an employee. O. Reg. 137/15, s. 11(1).", Breach(verdict, "R3").Text);
    }

    [Theory]
    [InlineData(AdultKind.Employee, true)]
    [InlineData(AdultKind.EmployeeStudent, true)]
    [InlineData(AdultKind.DutyParent, true)]
    [InlineData(AdultKind.Volunteer, false)]
    [InlineData(AdultKind.Student, false)]
    [InlineData(AdultKind.ResourceConsultant, false)]
    public void WhoCounts(AdultKind kind, bool counts) => Assert.Equal(counts, RatioGuard.Counts(kind, supervisorCounts: true));

    [Fact]
    public void SupervisorCounts_OnlyWhenAllowed()
    {
        var adults = new[] { new AdultInRoom("Sam", AdultKind.Supervisor, IsQualified: true) };

        var counts = Check(Toddlers(5, 0, Eleven) with { Adults = adults });
        var doesNot = Check(Toddlers(5, 0, Eleven) with { Adults = adults, SupervisorCounts = false });

        Assert.Equal(1, counts.CountingStaff);
        Assert.NotEqual(RoomState.Over, counts.State);
        Assert.Equal(0, doesNot.CountingStaff);
        Assert.Equal(RoomState.Over, doesNot.State);
        Assert.Contains(doesNot.Findings, f => f is { Rule: "R3", IsBreach: false, Message: "The supervisor doesn't count toward the ratio right now." });
        // The supervisor is still an employee, so the children aren't alone with a volunteer.
        Assert.DoesNotContain(doesNot.Findings, f => f.Rule == "R3" && f.IsBreach);
        Assert.Equal(1, doesNot.QualifiedPresent);
    }

    [Fact]
    public void QualifiedPresent_CountsStaffNotVolunteers()
    {
        var adults = new[] { new AdultInRoom("Ana", AdultKind.Employee, IsQualified: true), new AdultInRoom("Ben", AdultKind.Volunteer, IsQualified: true) };

        Assert.Equal(1, Check(Toddlers(3, 0, Eleven) with { Adults = adults }).QualifiedPresent);
    }

    // ---- R4 ----

    [Theory]
    [InlineData(4, 600, 660, true)] // Fewer than 5: all day.
    [InlineData(5, 329, 660, true)] // 5 or 6: under half the day so far.
    [InlineData(6, 330, 660, false)] // Half the day used.
    [InlineData(7, 0, 660, false)] // 7 or more: never.
    public void SupervisorCounts_ByFullTimeStaffNeeded(int needed, int minutesCounted, int openMinutes, bool counts) =>
        Assert.Equal(counts, RatioGuard.SupervisorCounts(needed, minutesCounted, openMinutes, Ontario));

    [Fact]
    public void FullTimeStaffNeeded_AddsUpEachRoomsCapacityAtItsRatio()
    {
        var needed = RatioGuard.FullTimeStaffNeeded(
        [
            (Ontario.For(AgeGroup.Infant), 10), // 3
            (Ontario.For(AgeGroup.Toddler), 15), // 3
            (Ontario.For(AgeGroup.Preschool), 17), // 3
        ]);

        Assert.Equal(9, needed);
    }

    // ---- R5 ----

    [Theory]
    [InlineData(7, 0, true, 8, 30)] // Opening: the arrival window starts.
    [InlineData(8, 29, true, 8, 30)]
    [InlineData(8, 30, false, 0, 0)] // The window is half-open.
    [InlineData(16, 59, false, 0, 0)]
    [InlineData(17, 0, true, 18, 0)] // The last 60 minutes before closing.
    [InlineData(17, 59, true, 18, 0)]
    public void LongProgram_ArrivalAndDepartureWindows(int hour, int minute, bool reduced, int untilHour, int untilMinute)
    {
        var verdict = Check(Toddlers(8, 1, new TimeOnly(hour, minute)));

        Assert.Equal(reduced, verdict.IsReduced);
        Assert.Equal(reduced ? new TimeOnly(untilHour, untilMinute) : null, verdict.ReducedUntil);
    }

    [Fact]
    public void ShortProgram_LastThirtyMinutes_IsReduced()
    {
        Assert.True(Check(Toddlers(8, 1, new TimeOnly(16, 30), ShortDay)).IsReduced);
        Assert.False(Check(Toddlers(8, 1, new TimeOnly(16, 29), ShortDay)).IsReduced);
    }

    [Fact]
    public void RestPeriod_ReducesToddlersInALongProgram()
    {
        var room = Toddlers(8, 1, new TimeOnly(13, 0)) with { RestPeriod = new RestPeriod(new TimeOnly(12, 30), 120) };

        var verdict = Check(room);

        Assert.True(verdict.IsReduced);
        Assert.Equal(new TimeOnly(14, 30), verdict.ReducedUntil);
        Assert.False(Check(room with { LocalTime = new TimeOnly(14, 30) }).IsReduced);
    }

    [Fact]
    public void RestPeriod_DoesNothingInAShortProgram()
    {
        var room = Toddlers(8, 1, new TimeOnly(14, 0), ShortDay) with { RestPeriod = new RestPeriod(new TimeOnly(13, 30), 60) };

        Assert.False(Check(room).IsReduced);
    }

    [Fact]
    public void TwentyFourHourCentre_RestPeriodsOnly()
    {
        var day = new ProgramDay(null, null, IsOpen24Hours: true);
        var room = Toddlers(8, 1, new TimeOnly(0, 15), day) with { RestPeriod = new RestPeriod(new TimeOnly(13, 0), 90) };

        Assert.False(Check(room).IsReduced);
        Assert.True(Check(room with { LocalTime = new TimeOnly(13, 45) }).IsReduced);
    }

    [Fact]
    public void NoOpeningHours_NoReducedRatio()
    {
        Assert.False(Check(Toddlers(8, 1, new TimeOnly(7, 15), new ProgramDay(null, null))).IsReduced);
    }

    [Theory]
    [InlineData(AgeGroup.Toddler, 8, 1, 9)]
    [InlineData(AgeGroup.Preschool, 12, 1, 13)]
    [InlineData(AgeGroup.Kindergarten, 20, 1, 21)]
    [InlineData(AgeGroup.PrimaryJuniorSchoolAge, 23, 1, 24)]
    public void ReducedRatio_GoesNoLowerThanThePacksFloor(AgeGroup ageGroup, int children, int staff, int oneTooMany)
    {
        var rule = Ontario.For(ageGroup);
        RoomNow Room(int count) => new("Room", ageGroup, rule.MaxGroupSize!.Value, Children(count, rule.MinAgeMonths), Educators(staff), new TimeOnly(7, 10), LongDay);

        Assert.Equal(RoomState.AtTheLimit, Check(Room(children)).State);
        var over = Check(Room(oneTooMany));
        Assert.Equal(RoomState.Over, over.State);
        Assert.Contains(", even at the reduced ratio of 1:", Breach(over, "R1").Message);
        Assert.Equal("O. Reg. 137/15, s. 8(1) and (4).", Breach(over, "R1").Source);
    }

    // ---- R6 ----

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(3, 0, 1)]
    [InlineData(4, 0, 2)]
    [InlineData(0, 5, 1)]
    [InlineData(3, 5, 1)] // The larger of the two, not their sum (an interpretation for the advisor).
    [InlineData(4, 5, 2)]
    public void PremisesAdultsRequired(int infants, int others, int required) =>
        Assert.Equal(required, RatioGuard.CheckPremises(infants, others, adultsPresent: 2, Ontario).AdultsRequired);

    // ---- R7 ----

    [Theory]
    [InlineData(AgeGroup.Infant, 10, 1)] // 3 staff, 1 of 3.
    [InlineData(AgeGroup.Toddler, 15, 1)]
    [InlineData(AgeGroup.Preschool, 24, 2)]
    [InlineData(AgeGroup.Kindergarten, 26, 1)]
    [InlineData(AgeGroup.JuniorSchoolAge, 20, 1)]
    [InlineData(AgeGroup.Toddler, 0, 1)] // Never fewer than 1.
    public void QualifiedRequired_ByEnrolment(AgeGroup ageGroup, int enrolled, int qualified) =>
        Assert.Equal(qualified, RatioGuard.CheckQualified("Room", Ontario.For(ageGroup), enrolled, qualifiedEmployed: 0).QualifiedRequired);

    // ---- R8 ----

    [Theory]
    [InlineData(AgeGroup.Toddler, 13, 3)] // The manual's example: 20% of 13 is 2.6, so 3.
    [InlineData(AgeGroup.Toddler, 12, 2)] // 2.4 rounds down.
    [InlineData(AgeGroup.Toddler, 15, 3)]
    [InlineData(AgeGroup.Preschool, 24, 5)] // 4.8.
    [InlineData(AgeGroup.Kindergarten, 26, 7)] // 6.5 rounds up.
    [InlineData(AgeGroup.PrimaryJuniorSchoolAge, 30, 8)] // 7.5.
    [InlineData(AgeGroup.JuniorSchoolAge, 20, 5)]
    [InlineData(AgeGroup.Infant, 10, 0)] // No younger group.
    public void YoungerChildrenAllowed_MatchesTheManualsTable(AgeGroup ageGroup, int capacity, int allowed) =>
        Assert.Equal(allowed, RatioGuard.YoungerChildrenAllowed(Ontario.For(ageGroup), capacity));

    [Fact]
    public void YoungerChild_InAKindergartenRoom_BringsInPreschoolRules()
    {
        // 40 months is below kindergarten's 44 and inside preschool's 30 to 72.
        var room = new RoomNow("Kindergarten room", AgeGroup.Kindergarten, 26, [.. Children(9, 60), new ChildInRoom("Young", 40)], Educators(1), Eleven, LongDay);

        var verdict = Check(room);

        Assert.Equal(AgeGroup.Preschool, verdict.RuleApplied);
        Assert.Equal(2, verdict.StaffRequired);
        Breach(verdict, "R8");
    }

    [Fact]
    public void YoungerChild_InAPrimaryRoom_IsKindergartenAge()
    {
        // 50 months is both preschool and kindergarten age; the later-starting group is the one meant.
        var room = new RoomNow("School room", AgeGroup.PrimaryJuniorSchoolAge, 30, [.. Children(10, 100), new ChildInRoom("Young", 50)], Educators(1), Eleven, LongDay, MixedAgeApproval: "A-1");

        var verdict = Check(room);

        Assert.Equal(AgeGroup.PrimaryJuniorSchoolAge, verdict.RuleApplied);
        Assert.Empty(verdict.Findings);
    }

    // ---- R9 ----

    private static FamilyGroupVerdict Family(int older, int under24, int under12, int staff) =>
        RatioGuard.CheckFamilyGroup(
            new FamilyGroupNow("Family room", [.. Children(older, 40), .. Children(under24, 18), .. Children(under12, 6)], Educators(staff)),
            Ontario);

    [Theory]
    [InlineData(3, 3, 0, 1)] // 6 children, 3 under 24 months: 1 staff.
    [InlineData(2, 4, 0, 2)] // 6 children, 4 under 24 months: 2.
    [InlineData(7, 0, 0, 2)] // 7 children: 2.
    [InlineData(10, 0, 0, 2)]
    [InlineData(10, 0, 1, 3)] // 11 children with one under 12 months: 3.
    [InlineData(11, 0, 0, 2)] // 11 children, none under 12 months: 2.
    [InlineData(0, 0, 0, 0)]
    public void FamilyGroup_StaffRequired(int older, int under24, int under12, int required) =>
        Assert.Equal(required, Family(older, under24, under12, staff: 3).StaffRequired);

    [Fact]
    public void FamilyGroup_QualifiedRequired()
    {
        Assert.Equal(1, Family(7, 0, 0, 2).QualifiedRequired);
        Assert.Equal(2, Family(10, 0, 1, 3).QualifiedRequired);
    }

    [Fact]
    public void FamilyGroup_Limits()
    {
        Assert.Equal(RoomState.AtTheLimit, Family(15, 0, 0, 2).State);
        var tooMany = Family(16, 0, 0, 2);
        Assert.Equal(RoomState.Over, tooMany.State);
        Assert.Contains(tooMany.Findings, f => f.Message == "Family room has 16 children; a family age group may have at most 15.");

        var tooYoung = Family(2, 7, 0, 2);
        Assert.Equal(RoomState.Over, tooYoung.State);
        Assert.Contains(tooYoung.Findings, f => f.Message == "Family room has 7 children under 24 months; a family age group may have at most 6.");
    }

    [Fact]
    public void FamilyGroup_ShortOfStaff_IsOver()
    {
        var verdict = Family(5, 2, 0, 1);

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal(
            "Family room needs 2 staff for 7 children, 2 under 24 months; 1 signed in. O. Reg. 137/15, s. 8.1 and Schedule 4.",
            Assert.Single(verdict.Findings).Text);
    }

    [Fact]
    public void FamilyGroup_WithoutAFamilyRule_Throws()
    {
        var rules = Ontario with { Family = null };

        Assert.Throws<InvalidOperationException>(() => RatioGuard.CheckFamilyGroup(new FamilyGroupNow("Family room", [], []), rules));
    }

    // ---- The rule pack ----

    [Fact]
    public void OntarioPack_GuardData()
    {
        Assert.Equal((6, 4), (Ontario.TwoAdultsFromChildren, Ontario.TwoAdultsFromInfants));
        Assert.False(Ontario.For(AgeGroup.Infant).MayBeReduced);
        Assert.False(Ontario.For(AgeGroup.JuniorSchoolAge).MayBeReduced);
        Assert.True(Ontario.For(AgeGroup.Toddler).MayBeReduced);
    }

    // ---- In French (Milestone 4.4, task 5) ----

    [Fact]
    public void Findings_ReadInFrench_WhileFrenchIsChosen_AndAsBeforeInEnglish()
    {
        Assert.Equal(
            "Toddler room a besoin de 2 membres du personnel pour 6 enfants; présents en salle : 1. Règl. de l'Ont. 137/15, par. 8(1) et annexe 1.",
            Languages.In(Languages.French, () => Breach(Check(Toddlers(6, 1, Eleven)), "R1").Text));
        Assert.Equal(
            "Toddler room compte 3 enfants n'ayant pas l'âge d'un groupe de tout-petits. Un groupe de tout-petits ne peut inclure des enfants plus jeunes qu'avec l'approbation du directeur du Ministère; d'ici là, les règles « nourrissons » s'appliquent à toute la salle. Règl. de l'Ont. 137/15, par. 7(2) et par. 8(2) et (3).",
            Languages.In(Languages.French, () => Breach(Check(MixedToddlerRoom(3, approval: null)), "R8").Text));
        Assert.Equal(
            "Le centre doit avoir au moins 2 adultes sur les lieux pour 6 enfants; 1 est là. Règl. de l'Ont. 137/15, par. 8(6).",
            Languages.In(Languages.French, () => RatioGuard.CheckPremises(infants: 0, otherChildren: 6, adultsPresent: 1, Ontario).Finding?.Text));
        Assert.Equal(
            "Toddler room needs 2 staff for 6 children; 1 signed in. O. Reg. 137/15, s. 8(1) and Schedule 1.",
            Languages.In(Languages.English, () => Breach(Check(Toddlers(6, 1, Eleven)), "R1").Text));
    }
}
