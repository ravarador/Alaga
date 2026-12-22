using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 7: who has to be on duty (docs/design/ratio-spec-alberta.md, A6 and A7).
/// Section numbers are Schedule 1's of Alta. Reg. 143/2008.
/// </summary>
public class StaffingGuardTests
{
    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);
    private static readonly GuardRules Ontario = GuardRuleBook.ToGuardRules(OntarioRules.Pack2015, OntarioRules.Ratios2015);
    private static readonly TimeOnly MidMorning = new(10, 30);

    private static readonly PersonOnDuty Level2 = new(AdultKind.Employee, IsQualified: true);
    private static readonly PersonOnDuty Level1 = new(AdultKind.Employee);

    private static IEnumerable<PersonOnDuty> Staff(int qualified, int others) =>
        Enumerable.Repeat(Level2, qualified).Concat(Enumerable.Repeat(Level1, others));

    // ---- The share at Level 2 or higher, ss. 30(a), 30.1(a) and 30.2(1)(a) ----

    [Theory]
    [InlineData(CareProgram.DayCare, 1, 1)]
    [InlineData(CareProgram.DayCare, 3, 1)]
    [InlineData(CareProgram.DayCare, 4, 2)] // One in every 3, rounded up.
    [InlineData(CareProgram.DayCare, 6, 2)]
    [InlineData(CareProgram.DayCare, 7, 3)]
    [InlineData(CareProgram.OutOfSchoolCare, 4, 1)]
    [InlineData(CareProgram.OutOfSchoolCare, 5, 2)] // One in every 4.
    [InlineData(CareProgram.PreschoolCare, 4, 1)]
    [InlineData(CareProgram.PreschoolCare, 5, 2)]
    public void TheShareAtLevel2_IsOneInThreeOrFour(CareProgram program, int staff, int needed)
    {
        Assert.Null(StaffingGuard.QualifiedShare(program, Staff(needed, staff - needed), MidMorning, Alberta)!.Finding);
        var short1 = StaffingGuard.QualifiedShare(program, Staff(needed - 1, staff - needed + 1), MidMorning, Alberta)!;
        Assert.Equal((needed - 1, needed), (short1.Have, short1.Needed));
        Assert.Equal("R7", short1.Finding!.Rule);
    }

    [Theory]
    [InlineData(8, 29, false)]
    [InlineData(8, 30, true)]
    [InlineData(16, 29, true)]
    [InlineData(16, 30, false)]
    public void InDaycare_ItAppliesFrom830To430(int hour, int minute, bool applies)
    {
        var at = new TimeOnly(hour, minute);

        Assert.Equal(applies, StaffingGuard.QualifiedShare(CareProgram.DayCare, Staff(0, 3), at, Alberta) is not null);
        // The other two programs' share has no hours.
        Assert.NotNull(StaffingGuard.QualifiedShare(CareProgram.OutOfSchoolCare, Staff(0, 3), at, Alberta));
        Assert.NotNull(StaffingGuard.QualifiedShare(CareProgram.PreschoolCare, Staff(0, 3), at, Alberta));
    }

    [Fact]
    public void WhatIsMissing_NamesTheProgramTheShareAndTheRule()
    {
        Assert.Equal(
            "Daycare has 1 of its 4 staff on duty at Level 2 or higher, and needs 2 (one in 3, from 8:30 AM to 4:30 PM). Alta. Reg. 143/2008, Schedule 1, s. 30(a).",
            StaffingGuard.QualifiedShare(CareProgram.DayCare, Staff(1, 3), MidMorning, Alberta)!.Finding!.Text);
        Assert.Equal(
            "Out-of-school care has 0 of its 2 staff on duty at Level 2 or higher, and needs 1 (one in 4). Alta. Reg. 143/2008, Schedule 1, s. 30.1(a).",
            StaffingGuard.QualifiedShare(CareProgram.OutOfSchoolCare, Staff(0, 2), MidMorning, Alberta)!.Finding!.Text);
        Assert.Equal(
            "Alta. Reg. 143/2008, Schedule 1, s. 30.2(1)(a).",
            StaffingGuard.QualifiedShare(CareProgram.PreschoolCare, Staff(0, 2), MidMorning, Alberta)!.Finding!.Source);
        Assert.Equal(
            "Garderie : niveau 2 ou plus pour 1 des 4 membres du personnel en service; il en faut 2 (un sur 3, de 8 h 30 à 16 h 30). Alta. Reg. 143/2008, Schedule 1, s. 30(a).",
            Languages.In(Languages.French, () => StaffingGuard.QualifiedShare(CareProgram.DayCare, Staff(1, 3), MidMorning, Alberta)!.Finding!.Text));
    }

    [Fact]
    public void AParentVolunteer_IsntOneOfPreschoolCaresStaffMembers()
    {
        var parents = Enumerable.Repeat(new PersonOnDuty(AdultKind.DutyParent), 4);

        // Four staff and four parents: one in four of the staff.
        Assert.Equal((1, 1), StaffingGuard.QualifiedShare(CareProgram.PreschoolCare, [.. Staff(1, 3), .. parents], MidMorning, Alberta) is { } v ? (v.Have, v.Needed) : default);
        // Only parents: no staff member to count.
        Assert.Null(StaffingGuard.QualifiedShare(CareProgram.PreschoolCare, parents, MidMorning, Alberta));
    }

    // ---- The supervisor, s. 26 ----

    [Fact]
    public void ASupervisorOrSomeoneInTheirPlace_IsThereWithDaycareOrOutOfSchoolChildren()
    {
        PersonOnDuty supervisor = new(AdultKind.Supervisor, true, Supervises: true), standIn = Level2 with { Supervises = true };

        var nobody = StaffingGuard.Supervisor([CareProgram.DayCare], [Level2, Level2], Alberta)!;
        Assert.Equal((0, 1), (nobody.Have, nobody.Needed));
        Assert.Equal(
            "Neither the program supervisor nor anyone designated to take their place is on duty. Alta. Reg. 143/2008, Schedule 1, s. 26(1) to (4).",
            nobody.Finding!.Text);
        Assert.Null(StaffingGuard.Supervisor([CareProgram.DayCare], [supervisor], Alberta)!.Finding);
        Assert.Null(StaffingGuard.Supervisor([CareProgram.OutOfSchoolCare, CareProgram.PreschoolCare], [standIn], Alberta)!.Finding);
        // Preschool care has no such rule, and nor does an empty building.
        Assert.Null(StaffingGuard.Supervisor([CareProgram.PreschoolCare], [Level2], Alberta));
        Assert.Null(StaffingGuard.Supervisor([], [], Alberta));
    }

    // ---- First aid, s. 25(3) ----

    [Fact]
    public void SomeoneWithFirstAid_IsAlwaysOnDuty_AndIsAStaffMember()
    {
        PersonOnDuty With(AdultKind? kind) => new(kind, HasFirstAid: true);

        Assert.Equal(
            "No staff member with a valid first aid certificate on file is on duty. Alta. Reg. 143/2008, Schedule 1, s. 25(3).",
            StaffingGuard.FirstAid(1, [Level2], Alberta)!.Finding!.Text);
        // A cook is a staff member; a volunteer, a parent and a student who isn't an employee aren't.
        AdultKind?[] everyone = [null, AdultKind.Employee, AdultKind.Supervisor, AdultKind.EmployeeStudent, AdultKind.DutyParent, AdultKind.Volunteer, AdultKind.Student, AdultKind.ResourceConsultant];
        Assert.Equal(
            [null, AdultKind.Employee, AdultKind.Supervisor, AdultKind.EmployeeStudent],
            everyone.Where(k => StaffingGuard.FirstAid(1, [With(k)], Alberta)!.Finding is null));
        Assert.Null(StaffingGuard.FirstAid(0, [], Alberta));
    }

    // ---- Under 18, s. 25(1.1) and (1.2) ----

    [Fact]
    public void EachPersonUnder18_HasAnAdultAtLevel2OfTheirOwn()
    {
        PersonOnDuty young = new(AdultKind.Employee, IsAdult: false), volunteer = new(AdultKind.Volunteer, IsAdult: false);

        Assert.Null(StaffingGuard.UnderEighteen(5, [Level2], Alberta));
        Assert.Null(StaffingGuard.UnderEighteen(0, [young], Alberta));
        Assert.Null(StaffingGuard.UnderEighteen(5, [young, Level2], Alberta)!.Finding);
        Assert.Null(StaffingGuard.UnderEighteen(5, [young, new(AdultKind.Supervisor, true)], Alberta)!.Finding);
        Assert.Equal(
            "Someone under 18 is on duty, and no adult at Level 2 or higher to supervise them. Alta. Reg. 143/2008, Schedule 1, s. 25(1.1) and (1.2).",
            StaffingGuard.UnderEighteen(5, [volunteer, Level1], Alberta)!.Finding!.Text);
        // Someone under 18 at Level 2 can't supervise the other.
        Assert.NotNull(StaffingGuard.UnderEighteen(5, [volunteer, young with { IsQualified = true }], Alberta)!.Finding);
        var two = StaffingGuard.UnderEighteen(5, [young, volunteer, Level2], Alberta)!;
        Assert.Equal((1, 2), (two.Have, two.Needed));
        Assert.Equal("2 people under 18 are on duty, and each needs their own adult at Level 2 or higher to supervise them: 1 on duty.", two.Finding!.Message);
        // A cook of 17 isn't with the children.
        Assert.Null(StaffingGuard.UnderEighteen(5, [new(null, IsAdult: false)], Alberta));
    }

    [Fact]
    public void Ontario_HasNoneOfTheseRules()
    {
        Assert.Null(StaffingGuard.QualifiedShare(CareProgram.DayCare, Staff(0, 3), MidMorning, Ontario));
        Assert.Null(StaffingGuard.Supervisor([CareProgram.DayCare], [Level1], Ontario));
        Assert.Null(StaffingGuard.FirstAid(5, [Level1], Ontario));
        Assert.Null(StaffingGuard.UnderEighteen(5, [new(AdultKind.Employee, IsAdult: false)], Ontario));
    }

    // ---- The two adults on the premises, s. 28(1) ----

    [Fact]
    public void AStaffMemberUnder18_IsntOneOfTheTwoAdults_ExceptInPreschoolCare()
    {
        (AdultKind?, bool) grace = (AdultKind.Employee, true), kai = (AdultKind.Employee, false), cook = (null, true), helper = (AdultKind.Volunteer, true);

        Assert.Equal(1, RatioGuard.AdultsOnPremises([grace, kai], preschoolCareOnly: false, Alberta));
        Assert.Equal(2, RatioGuard.AdultsOnPremises([grace, cook, kai, helper], preschoolCareOnly: false, Alberta));
        // S. 28(1)(c): two staff members, at least one of them an adult.
        Assert.Equal(2, RatioGuard.AdultsOnPremises([grace, kai], preschoolCareOnly: true, Alberta));
        Assert.Equal(0, RatioGuard.AdultsOnPremises([kai, kai], preschoolCareOnly: true, Alberta));
        // Ontario counts everyone signed in, as before.
        Assert.Equal(3, RatioGuard.AdultsOnPremises([grace, kai, helper], preschoolCareOnly: false, Ontario));
    }

    // ---- Alone with children ----

    [Fact]
    public void ARoomWithOnlySomeoneWhoMayntBeAlone_GetsANote_NotABreach()
    {
        AdultInRoom grace = new("Grace Mensah", AdultKind.Employee, true), kai = new("Kai Olsen", AdultKind.Employee, MayBeAlone: false), noor = new("Noor Haddad", AdultKind.Employee, MayBeAlone: false);
        IReadOnlyList<ChildInRoom> children = [new("Maya", 40), new("Theo", 41)];
        RoomVerdict Check(IReadOnlyList<ChildInRoom> here, params AdultInRoom[] adults) => RatioGuard.Check(
            new RoomNow("Poplar", AgeGroup.DayCare3Years, 16, here, adults, MidMorning, new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0)), null, SupervisorCounts: false), Alberta);

        var alone = Check(children, kai);
        Assert.Equal(RoomState.Ok, alone.State);
        var note = Assert.Single(alone.Findings);
        Assert.Equal((false, "R11"), (note.IsBreach, note.Rule));
        Assert.Equal(
            "Kai Olsen may not be alone with the children yet: another staff member has to supervise this room too. Alta. Reg. 143/2008, Schedule 1, ss. 25 and 29(2).",
            note.Text);
        Assert.StartsWith("None of the 2 people signed in may be alone with the children yet:", Assert.Single(Check(children, kai, noor).Findings).Message, StringComparison.Ordinal);
        Assert.Empty(Check(children, kai, grace).Findings);
        Assert.Empty(Check([], kai).Findings);
    }
}
