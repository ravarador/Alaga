using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 4: the ratio guard on Alberta's rule pack, against
/// docs/design/ratio-spec-alberta.md. The first 20 cases are the spec's situations, in its order;
/// the rest are each rule's edges. Section numbers are Schedule 1's of Alta. Reg. 143/2008.
/// </summary>
public class AlbertaRatioGuardTests
{
    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);

    /// <summary>A centre open 6:30 to 17:30: 11 hours.</summary>
    private static readonly ProgramDay LongDay = new(new TimeOnly(6, 30), new TimeOnly(17, 30));

    private static readonly TimeOnly MidMorning = new(10, 30);
    private static readonly RestPeriod Rest = new(new TimeOnly(12, 30), 120);
    private static readonly TimeOnly AtRest = new(13, 0);

    // Ages in months, one inside each group.
    private const int Baby = 6, One = 14, Two = 28, Three = 40, Four = 54;

    private static IReadOnlyList<ChildInRoom> Children(params (int Count, int AgeMonths)[] groups) =>
        groups.SelectMany(g => Enumerable.Range(1, g.Count).Select(i => new ChildInRoom($"Child {g.AgeMonths}.{i}", g.AgeMonths))).ToList();

    private static IReadOnlyList<AdultInRoom> Adults(int count, AdultKind kind = AdultKind.Employee) =>
        Enumerable.Range(1, count).Select(i => new AdultInRoom($"{kind} {i}", kind)).ToList();

    private static RoomNow Room(AgeGroup ageGroup, int staff, TimeOnly at, params (int Count, int AgeMonths)[] children) =>
        new("Poplar", ageGroup, 20, Children(children), Adults(staff), at, LongDay, Rest, SupervisorCounts: false);

    private static RoomVerdict Check(RoomNow room) => RatioGuard.Check(room, Alberta);

    private static Finding Breach(RoomVerdict verdict, string rule) => Assert.Single(verdict.Findings, f => f.IsBreach && f.Rule == rule);

    private static Finding Note(RoomVerdict verdict, string rule) => Assert.Single(verdict.Findings, f => !f.IsBreach && f.Rule == rule);

    // ---- The spec's 20 situations ----

    [Theory]
    [InlineData(1, AgeGroup.InfantUnder12Months, 3, Baby, 1, true)]
    [InlineData(2, AgeGroup.InfantUnder12Months, 4, Baby, 1, false)]
    [InlineData(3, AgeGroup.InfantUnder12Months, 7, Baby, 3, false)] // Enough staff, but at most 6 in a group.
    [InlineData(4, AgeGroup.Infant12To18Months, 8, One, 2, true)]
    [InlineData(5, AgeGroup.Infant12To18Months, 9, One, 3, false)] // At most 8.
    [InlineData(6, AgeGroup.DayCare19MonthsTo2Years, 12, Two, 2, true)]
    [InlineData(7, AgeGroup.DayCare3Years, 16, Three, 2, true)]
    [InlineData(8, AgeGroup.DayCare4YearsAndOlder, 20, Four, 2, true)]
    public void Situations01To08_OneAgeGroupAwake(int situation, AgeGroup ageGroup, int children, int ageMonths, int staff, bool allowed) =>
        Assert.True(allowed == (Check(Room(ageGroup, staff, MidMorning, (children, ageMonths))).State != RoomState.Over), $"Situation {situation}");

    [Theory]
    [InlineData(9, AgeGroup.InfantUnder12Months, 6, Baby)]
    [InlineData(10, AgeGroup.DayCare19MonthsTo2Years, 12, Two)]
    [InlineData(11, AgeGroup.DayCare3Years, 16, Three)]
    [InlineData(12, AgeGroup.DayCare4YearsAndOlder, 20, Four)]
    public void Situations09To12_AtRest_OneStaffMemberMayTakeTheWholeGroup(int situation, AgeGroup ageGroup, int children, int ageMonths)
    {
        var verdict = Check(Room(ageGroup, 1, AtRest, (children, ageMonths)));

        Assert.True(verdict.State == RoomState.AtTheLimit, $"Situation {situation}");
        Assert.True(verdict.IsReduced);
        Assert.Equal(new TimeOnly(14, 30), verdict.ReducedUntil);
        Assert.Empty(verdict.Findings);
    }

    [Theory]
    [InlineData(13, AgeGroup.DayCare19MonthsTo2Years, 12, Two, 7)] // Ontario's arrival window.
    [InlineData(14, AgeGroup.DayCare3Years, 16, Three, 17)] // Ontario's departure window.
    public void Situations13And14_NoLowerRatioAtArrivalOrDeparture(int situation, AgeGroup ageGroup, int children, int ageMonths, int hour)
    {
        var verdict = Check(Room(ageGroup, 1, new TimeOnly(hour, 0), (children, ageMonths)));

        Assert.True(verdict.State == RoomState.Over, $"Situation {situation}");
        Assert.False(verdict.IsReduced);
        Assert.Equal($"Poplar needs 2 staff for {children} children; 1 signed in. Alta. Reg. 143/2008, Schedule 1, s. 27(1).", Breach(verdict, "R1").Text);
        // Nor a word about a reduced ratio.
        Assert.DoesNotContain(verdict.Findings, f => f.Rule == "R5");
    }

    [Fact]
    public void Situation15_MostlyThrees_FollowTheThrees()
    {
        var verdict = Check(Room(AgeGroup.DayCare3Years, 2, MidMorning, (5, Two), (8, Three)));

        Assert.NotEqual(RoomState.Over, verdict.State);
        Assert.Equal((AgeGroup.DayCare3Years, 2, 16), (verdict.RuleApplied, verdict.StaffRequired, verdict.MaxGroupSize));
        Assert.Empty(verdict.Findings);
    }

    [Fact]
    public void Situation16_MostlyTwos_FollowTheTwos_EvenInARoomForThrees()
    {
        var verdict = Check(Room(AgeGroup.DayCare3Years, 2, MidMorning, (8, Two), (5, Three)));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal((AgeGroup.DayCare19MonthsTo2Years, 3, 12), (verdict.RuleApplied, verdict.StaffRequired, verdict.MaxGroupSize));
        Assert.Equal(
            "Poplar follows the ratio for a group aged 19 months to under 3 years: 8 of its 13 children are that age. Alta. Reg. 143/2008, Schedule 1, s. 27(3).",
            Note(verdict, "R8").Text);
        Assert.Equal("Poplar needs 3 staff for 13 children; 2 signed in.", Breach(verdict, "R1").Message);
        Assert.Equal("Poplar has 13 children; a group aged 19 months to under 3 years may have at most 12.", Breach(verdict, "R2").Message);
    }

    [Fact]
    public void Situation17_MostlyFours_FollowTheFours() =>
        Assert.NotEqual(RoomState.Over, Check(Room(AgeGroup.DayCare4YearsAndOlder, 2, MidMorning, (4, Three), (9, Four))).State);

    [Theory]
    [InlineData(18, 6, 360, true)] // Half of an 11-hour day has passed. In Ontario the supervisor would stop counting.
    [InlineData(19, 7, 0, false)]
    public void Situations18And19_TheSupervisorCountsAllDay_BelowSevenFullTimeStaff(int situation, int staffNeeded, int minutesCounted, bool counts) =>
        Assert.True(counts == RatioGuard.SupervisorCounts(staffNeeded, minutesCounted, 660, Alberta), $"Situation {situation}");

    [Fact]
    public void Situation20_SevenChildren_NeedTwoAdultsInTheBuilding()
    {
        var verdict = RatioGuard.CheckPremises(infants: 0, otherChildren: 7, adultsPresent: 1, Alberta);

        Assert.Equal((RoomState.Over, 2), (verdict.State, verdict.AdultsRequired));
        Assert.Equal(
            "The centre needs at least 2 adult staff members on duty for 7 children; 1 is here. Alta. Reg. 143/2008, Schedule 1, s. 28(1).",
            verdict.Finding?.Text);
        Assert.Equal(
            "Le centre doit avoir au moins 2 membres du personnel adultes en service pour 7 enfants; 1 est là. Alta. Reg. 143/2008, Schedule 1, s. 28(1).",
            Languages.In(Languages.French, () => RatioGuard.CheckPremises(infants: 0, otherChildren: 7, adultsPresent: 1, Alberta).Finding?.Text));
        Assert.Equal(RoomState.Ok, RatioGuard.CheckPremises(3, 3, 1, Alberta).State);
        Assert.Equal(RoomState.Over, RatioGuard.CheckPremises(4, 3, 1, Alberta).State);
    }

    /// <summary>S. 28(1) asks for staff members; s. 28(2) makes a parent volunteer one in preschool care.</summary>
    [Fact]
    public void TheTwoAdults_AreStaffMembers_AndParentsOnlyInPreschoolCare()
    {
        AdultKind?[] everyone = [null, AdultKind.Employee, AdultKind.Supervisor, AdultKind.EmployeeStudent, AdultKind.DutyParent, AdultKind.Volunteer, AdultKind.Student, AdultKind.ResourceConsultant];

        Assert.Equal([null, AdultKind.Employee, AdultKind.Supervisor, AdultKind.EmployeeStudent],
            everyone.Where(k => RatioGuard.CountsOnPremises(k, parentVolunteersCount: false, Alberta)));
        Assert.Equal([null, AdultKind.Employee, AdultKind.Supervisor, AdultKind.EmployeeStudent, AdultKind.DutyParent],
            everyone.Where(k => RatioGuard.CountsOnPremises(k, parentVolunteersCount: true, Alberta)));

        // Ontario's count is unchanged: anyone signed in.
        var ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);
        Assert.All(everyone, k => Assert.True(RatioGuard.CountsOnPremises(k, parentVolunteersCount: false, ontario)));
    }

    // ---- Mixed ages, s. 27(3) ----

    [Fact]
    public void TwoEqualGroups_FollowTheYounger()
    {
        var verdict = Check(Room(AgeGroup.DayCare3Years, 2, MidMorning, (6, Two), (6, Three)));

        Assert.Equal(AgeGroup.DayCare19MonthsTo2Years, verdict.RuleApplied);
        Assert.Equal(
            "Poplar follows the ratio for a group aged 19 months to under 3 years, the youngest here: no age group has more than half of the children.",
            Note(verdict, "R8").Message);
    }

    [Fact]
    public void ThreeGroups_WithNoneOverHalf_FollowTheYoungest_AndWithOneOverHalf_FollowIt()
    {
        var none = Check(Room(AgeGroup.DayCare3Years, 2, MidMorning, (4, Two), (5, Three), (4, Four)));
        Assert.Equal((AgeGroup.DayCare19MonthsTo2Years, RoomState.Over), (none.RuleApplied, none.State));

        var fours = Check(Room(AgeGroup.DayCare3Years, 2, MidMorning, (2, Two), (3, Three), (8, Four)));
        Assert.Equal((AgeGroup.DayCare4YearsAndOlder, RoomState.Ok), (fours.RuleApplied, fours.State));
    }

    [Fact]
    public void AnEmptyRoom_FollowsItsOwnAgeGroup()
    {
        var verdict = Check(Room(AgeGroup.DayCare3Years, 1, MidMorning));

        Assert.Equal((RoomState.Ok, AgeGroup.DayCare3Years, 0), (verdict.State, verdict.RuleApplied, verdict.StaffRequired));
        Assert.Empty(verdict.Findings);
    }

    [Fact]
    public void TheMajorityDecidesTheRestRatioToo()
    {
        var verdict = Check(Room(AgeGroup.DayCare3Years, 1, AtRest, (5, Two), (8, Three)));

        Assert.Equal((RoomState.Ok, 1, true), (verdict.State, verdict.StaffRequired, verdict.IsReduced)); // 1:16.
    }

    [Theory]
    [InlineData(8, 29, 3, false)]
    [InlineData(8, 30, 3, true)]
    [InlineData(16, 29, 3, true)]
    [InlineData(16, 30, 3, false)]
    [InlineData(10, 30, 2, false)] // Fewer than 3 infants at the centre: the rule doesn't apply.
    public void InfantsStayOutOfMixedGroups_From830To430_AtACentreWithThreeOrMore(int hour, int minute, int infantsAtCentre, bool breach)
    {
        var verdict = Check(Room(AgeGroup.DayCare19MonthsTo2Years, 2, new TimeOnly(hour, minute), (2, One), (6, Two)) with { InfantsAtCentre = infantsAtCentre });

        if (!breach)
        {
            Assert.NotEqual(RoomState.Over, verdict.State);
            Assert.Empty(verdict.Findings);
            return;
        }
        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal(
            "Poplar has 2 infants in a group of mixed ages. From 8:30 AM to 4:30 PM, a centre with 3 or more infants keeps each infant age group on its own, "
            + "unless it has an exemption. Alta. Reg. 143/2008, Schedule 1, s. 27(4).",
            Breach(verdict, "R8").Text);
    }

    [Fact]
    public void TheTwoInfantGroups_StayApartFromEachOtherToo_UnlessTheCentreHasAnExemption()
    {
        var room = Room(AgeGroup.Infant12To18Months, 2, MidMorning, (1, Baby), (5, One)) with { InfantsAtCentre = 6 };

        Assert.Equal(RoomState.Over, Check(room).State);
        Assert.StartsWith("Poplar has 6 infants in a group of mixed ages.", Breach(Check(room), "R8").Message);
        Assert.NotEqual(RoomState.Over, Check(room with { MixedAgeApproval = "EX-2026-114" }).State);
    }

    [Fact]
    public void InfantsAtCentre_IsTheLargerOfLicensedPlacesAndChildren()
    {
        Assert.Equal(12, RatioGuard.InfantsAtCentre([(AgeGroup.InfantUnder12Months, 12), (AgeGroup.DayCare3Years, 16)], [Baby, One, Two], Alberta));
        // No infant room, but three children under 19 months.
        Assert.Equal(3, RatioGuard.InfantsAtCentre([(AgeGroup.DayCare19MonthsTo2Years, 12)], [Baby, One, 18, 19, Two], Alberta));
    }

    // ---- Rest, s. 27(2) ----

    [Fact]
    public void AChildWhoIsUp_EndsTheRestRatio()
    {
        var room = Room(AgeGroup.DayCare19MonthsTo2Years, 1, AtRest, (12, Two));
        var verdict = Check(room with { Children = [.. room.Children.Skip(1), room.Children[0] with { IsResting = false }] });

        Assert.Equal((RoomState.Over, false, 2), (verdict.State, verdict.IsReduced, verdict.StaffRequired));
        Assert.Equal("The rest ratio doesn't apply while 1 child is up. Alta. Reg. 143/2008, Schedule 1, s. 27(2).", Note(verdict, "R5").Text);
    }

    [Fact]
    public void OutsideTheRestPeriod_TheRestRatioAppliesOnlyWhileEveryChildIsAsleep()
    {
        var room = Room(AgeGroup.DayCare19MonthsTo2Years, 1, MidMorning, (12, Two));
        var asleep = room with { Children = [.. room.Children.Select(c => c with { IsResting = true })] };

        var verdict = Check(asleep);
        Assert.Equal((RoomState.AtTheLimit, true, null), (verdict.State, verdict.IsReduced, verdict.ReducedUntil));
        Assert.Equal(RoomState.Over, Check(asleep with { Children = [.. asleep.Children.Skip(1), room.Children[0]] }).State);
        // A room with no rest period at all works the same way.
        Assert.True(Check(asleep with { RestPeriod = null }).IsReduced);
    }

    [Fact]
    public void TooManyChildrenAtRest_NamesTheRestRatio()
    {
        var verdict = Check(Room(AgeGroup.DayCare19MonthsTo2Years, 1, AtRest, (13, Two)));

        Assert.Equal(
            "Poplar needs 2 staff for 13 children, even at the rest ratio of 1:12; 1 signed in. Alta. Reg. 143/2008, Schedule 1, s. 27(2).",
            Breach(verdict, "R1").Text);
        Assert.Equal("Alta. Reg. 143/2008, Schedule 1, s. 27(1).", Breach(verdict, "R2").Source);
    }

    [Theory]
    [InlineData(AgeGroup.OutOfSchoolCare, 16, 72)]
    [InlineData(AgeGroup.PreschoolCare3YearsAndOlder, 13, Three)]
    public void OutOfSchoolAndPreschoolCare_HaveNoRestRatio(AgeGroup ageGroup, int children, int ageMonths)
    {
        var verdict = Check(Room(ageGroup, 1, AtRest, (children, ageMonths)));

        Assert.Equal((RoomState.Over, false), (verdict.State, verdict.IsReduced));
        Assert.DoesNotContain(verdict.Findings, f => f.Rule == "R5");
    }

    [Fact]
    public void IsResting_FollowsTheNapsLogged()
    {
        static DateTimeOffset At(int hour, int minute = 0) => new(2027, 1, 12, hour, minute, 0, TimeSpan.Zero);
        static ReportEntryRecord Nap(DateTimeOffset from, DateTimeOffset? until) =>
            new(Guid.NewGuid(), Guid.NewGuid(), ReportEntryKind.Nap, from, from, StartedAtUtc: from, EndedAtUtc: until);
        var rest = At(12, 30);

        Assert.Null(RestRatio.IsResting([], At(13), rest));
        Assert.True(RestRatio.IsResting([Nap(At(12, 45), null)], At(13), rest));
        Assert.True(RestRatio.IsResting([Nap(At(12, 45), At(13, 30))], At(13), rest));
        // Woke during the rest period: up. Asleep again: resting.
        Assert.False(RestRatio.IsResting([Nap(At(12, 45), At(13, 30))], At(13, 30), rest));
        Assert.True(RestRatio.IsResting([Nap(At(12, 45), At(13, 30)), Nap(At(13, 40), null)], At(13, 45), rest));
        // A morning nap says nothing about the rest period; nor does one still to come.
        Assert.Null(RestRatio.IsResting([Nap(At(9), At(10))], At(13), rest));
        Assert.Null(RestRatio.IsResting([Nap(At(14), null)], At(13), rest));
        // With no rest period, a nap that ended says nothing either.
        Assert.Null(RestRatio.IsResting([Nap(At(12, 45), At(13, 30))], At(13, 45), null));
        // A nap nobody ended stops counting after the longest one a report accepts.
        Assert.True(RestRatio.IsResting([Nap(At(6), null)], At(12), rest));
        Assert.Null(RestRatio.IsResting([Nap(At(6), null)], At(12, 1), rest));
    }

    // ---- Who counts, ss. 1, 27(6) and (7), 27.1(2) and 27.2(2) ----

    [Theory]
    [InlineData(AdultKind.Volunteer, "1 volunteer signed in doesn't count toward the ratio. Alta. Reg. 143/2008, Schedule 1, s. 1 and s. 27.")]
    [InlineData(AdultKind.Student, "1 student who isn't an employee doesn't count toward the ratio. Alta. Reg. 143/2008, Schedule 1, s. 1 and s. 27.")]
    [InlineData(AdultKind.DutyParent, "1 parent volunteer signed in doesn't count toward the ratio. Alta. Reg. 143/2008, Schedule 1, s. 1 and s. 27.")]
    [InlineData(AdultKind.ResourceConsultant, "1 resource consultant signed in doesn't count toward the ratio. Alta. Reg. 143/2008, Schedule 1, s. 1 and s. 27.")]
    [InlineData(AdultKind.Supervisor, "The supervisor counts toward the ratio only while children are being dropped off or picked up, or when another staff member is unexpectedly absent. Alta. Reg. 143/2008, Schedule 1, s. 27(6) and (7).")]
    public void InDayCare_OnlyPrimaryStaffCount(AdultKind kind, string note)
    {
        var verdict = Check(Room(AgeGroup.DayCare3Years, 0, MidMorning, (3, Three)) with { Adults = Adults(1, kind) });

        Assert.Equal((RoomState.Over, 0), (verdict.State, verdict.CountingStaff));
        Assert.Equal(note, Note(verdict, "R3").Text);
        // The ratio itself is the breach: Alberta has no second rule about being left with a volunteer.
        Assert.Equal("R1", Assert.Single(verdict.Findings, f => f.IsBreach).Rule);
    }

    [Fact]
    public void TheSupervisorAlwaysCounts_InOutOfSchoolAndPreschoolCare_AndParentsInPreschoolCareOnly()
    {
        Assert.Equal(1, Counting(AgeGroup.OutOfSchoolCare, 72, AdultKind.Supervisor));
        Assert.Equal(1, Counting(AgeGroup.PreschoolCare3YearsAndOlder, Three, AdultKind.Supervisor));
        Assert.Equal(1, Counting(AgeGroup.PreschoolCareUnder3Years, Two, AdultKind.DutyParent));
        Assert.Equal(0, Counting(AgeGroup.OutOfSchoolCare, 72, AdultKind.DutyParent));

        static int Counting(AgeGroup ageGroup, int ageMonths, AdultKind kind) =>
            Check(Room(ageGroup, 0, MidMorning, (3, ageMonths)) with { Adults = Adults(1, kind) }).CountingStaff;
    }

    [Fact]
    public void FullTimeStaffNeeded_CountsTheRoomsOfOneProgram()
    {
        (AgeGroup, int)[] rooms =
        [
            (AgeGroup.InfantUnder12Months, 6), // 2
            (AgeGroup.DayCare3Years, 16), // 2
            (AgeGroup.DayCare4YearsAndOlder, 20), // 2
            (AgeGroup.OutOfSchoolCare, 30), // 2
        ];

        Assert.Equal(6, RatioGuard.FullTimeStaffNeeded(AgeGroup.DayCare3Years, rooms, Alberta));
        Assert.Equal(2, RatioGuard.FullTimeStaffNeeded(AgeGroup.OutOfSchoolCare, rooms, Alberta));
    }

    // ---- Out-of-school care, s. 27.1, and preschool care, s. 27.2 ----

    [Theory]
    [InlineData(15, 1, true)]
    [InlineData(16, 1, false)]
    [InlineData(30, 2, true)]
    [InlineData(31, 3, false)] // At most 30.
    public void OutOfSchoolCare_OneToFifteen_GroupsOfThirty(int children, int staff, bool allowed)
    {
        // Kindergarten and Grade 6 together: one ratio for every age.
        var verdict = Check(Room(AgeGroup.OutOfSchoolCare, staff, new TimeOnly(15, 30), (5, 62), (children - 5, 130)));

        Assert.Equal(allowed, verdict.State != RoomState.Over);
        Assert.All(verdict.Findings, f => Assert.Equal("Alta. Reg. 143/2008, Schedule 1, s. 27.1.", f.Source));
    }

    [Fact]
    public void PreschoolCare_HasNoMaximumGroup_AndFollowsItsYoungestChild()
    {
        var many = Check(Room(AgeGroup.PreschoolCare3YearsAndOlder, 4, MidMorning, (40, Three)));
        Assert.Equal((RoomState.Ok, null), (many.State, many.MaxGroupSize));

        var mixed = Check(Room(AgeGroup.PreschoolCare3YearsAndOlder, 1, MidMorning, (1, Two), (11, Three)));
        Assert.Equal((RoomState.Over, 2, AgeGroup.PreschoolCareUnder3Years), (mixed.State, mixed.StaffRequired, mixed.RuleApplied));
        Assert.Equal(
            "Poplar follows the ratio for a preschool care group under 3 years: its youngest children are that age. Alta. Reg. 143/2008, Schedule 1, s. 27.2(1).",
            Note(mixed, "R8").Text);
    }

    [Theory]
    [InlineData(AgeGroup.OutOfSchoolCare, 47, 72, "Poplar has 1 child under 4 years. Out-of-school care is for children that age and older. Alta. Reg. 143/2008, Schedule 1, s. 1.")]
    [InlineData(AgeGroup.PreschoolCareUnder3Years, 18, Two, "Poplar has 1 child under 19 months. Preschool care is for children that age and older. Alta. Reg. 143/2008, Schedule 1, s. 1.")]
    public void AChildTooYoungForTheProgram_IsABreach(AgeGroup ageGroup, int youngMonths, int othersMonths, string text)
    {
        var verdict = Check(Room(ageGroup, 2, MidMorning, (1, youngMonths), (3, othersMonths)));

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Equal(text, Breach(verdict, "R8").Text);
        Assert.Equal(RoomState.Ok, Check(Room(ageGroup, 2, MidMorning, (1, youngMonths + 1), (3, othersMonths))).State);
    }

    [Fact]
    public void AnOlderChild_StaysInTheOldestGroupOfTheProgram()
    {
        // The regulation gives day care's oldest group no upper age.
        var verdict = Check(Room(AgeGroup.DayCare4YearsAndOlder, 1, MidMorning, (3, 90)));

        Assert.Equal((RoomState.Ok, AgeGroup.DayCare4YearsAndOlder), (verdict.State, verdict.RuleApplied));
        Assert.Empty(verdict.Findings);
    }
}
