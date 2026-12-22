using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Alaga.Ratios;
using Alaga.Web.Localization;

namespace Alaga.UnitTests;

/// <summary>
/// Alberta plan, task 3: Alberta's age groups and their numbers, the words for them, and what the
/// guard does where Alberta's rules leave out a number Ontario's have. How Alberta's ratios work in
/// a room (mixed ages, rest, who counts) is task 4.
/// </summary>
public class AlbertaRulesTests
{
    private static readonly GuardRules Alberta = GuardRuleBook.ToGuardRules(AlbertaRules.Pack2021, AlbertaRules.Ratios2021);

    private static readonly AgeGroup[] DayCare =
    [
        AgeGroup.InfantUnder12Months, AgeGroup.Infant12To18Months, AgeGroup.DayCare19MonthsTo2Years, AgeGroup.DayCare3Years, AgeGroup.DayCare4YearsAndOlder,
    ];

    private static RatioRule Rule(AgeGroup ageGroup) => AlbertaRules.Ratios2021.Single(r => r.AgeGroup == ageGroup);

    // Early Learning and Child Care Regulation (Alta. Reg. 143/2008), ss. 27(1) and (2), 27.1 and 27.2,
    // as the province's handbook and its February 2021 summary list them.
    [Theory]
    [InlineData(AgeGroup.InfantUnder12Months, 0, 12, "1:3", 6, 6)]
    [InlineData(AgeGroup.Infant12To18Months, 12, 19, "1:4", 8, 8)]
    [InlineData(AgeGroup.DayCare19MonthsTo2Years, 19, 36, "1:6", 12, 12)]
    [InlineData(AgeGroup.DayCare3Years, 36, 48, "1:8", 16, 16)]
    [InlineData(AgeGroup.DayCare4YearsAndOlder, 48, 84, "1:10", 20, 20)]
    [InlineData(AgeGroup.OutOfSchoolCare, 48, 156, "1:15", 30, null)]
    [InlineData(AgeGroup.PreschoolCareUnder3Years, 19, 36, "1:6", null, null)]
    [InlineData(AgeGroup.PreschoolCare3YearsAndOlder, 36, 84, "1:12", null, null)]
    public void AlbertaPack_MatchesTheRegulation(AgeGroup ageGroup, int minMonths, int maxMonths, string ratio, int? maxGroup, int? childrenAtRest)
    {
        var rule = Rule(ageGroup);

        Assert.Equal((minMonths, maxMonths), (rule.MinAgeMonths, rule.MaxAgeMonths));
        Assert.Equal(ratio, rule.RatioText);
        Assert.Equal(maxGroup, rule.MaxGroupSize);
        Assert.Equal((childrenAtRest is null ? null : 1, childrenAtRest), (rule.ReducedStaff, rule.ReducedChildren));
        Assert.Null(rule.MixedAgePercent);
        Assert.Equal(AlbertaRules.Pack2021Id, rule.RulePackId);
    }

    /// <summary>S. 30: one of every three primary staff in daycare, one of every four in the other two.</summary>
    [Fact]
    public void AlbertaPack_QualifiedStaff_IsOneInThreeInDaycare_AndOneInFourElsewhere() =>
        Assert.All(AlbertaRules.Ratios2021, r => Assert.Equal(DayCare.Contains(r.AgeGroup) ? "1 of 3 staff" : "1 of 4 staff", r.QualifiedStaffText));

    /// <summary>Task 6: the sections Rooms shows beside each row's numbers. Ontario's groups have none of them.</summary>
    [Theory]
    [InlineData(CareProgram.DayCare, "ss. 27(1), 27(2), 30(a)")]
    [InlineData(CareProgram.OutOfSchoolCare, "ss. 27.1, 30.1(a)")]
    [InlineData(CareProgram.PreschoolCare, "ss. 27.2(1), 30.2(1)(a)")]
    public void EveryRow_NamesItsSections(CareProgram program, string sections)
    {
        var groups = AlbertaRules.Ratios2021.Select(r => r.AgeGroup).Where(g => AgeGroups.ProgramOf(g) == program).ToList();

        Assert.NotEmpty(groups);
        Assert.All(groups, g => Assert.Equal(sections, AlbertaRules.SectionsOf(g)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AlbertaRules.SectionsOf(AgeGroup.Toddler));
    }

    [Fact]
    public void AlbertaPack_HasOneRulePerAlbertaGroup_AndSharesNothingWithOntarios()
    {
        var groups = AlbertaRules.Ratios2021.Select(r => r.AgeGroup).ToList();

        Assert.Equal(Enum.GetValues<AgeGroup>().Except(OntarioRules.Ratios2015.Select(r => r.AgeGroup)), groups);
        Assert.Equal(groups.Distinct(), groups);
        Assert.Equal(16, AlbertaRules.Ratios2021.Concat(OntarioRules.Ratios2015).Select(r => r.Id).Append(AlbertaRules.Pack2021Id).Append(OntarioRules.Pack2015Id).Distinct().Count());
        Assert.Equal((Provinces.Alberta, new DateOnly(2021, 2, 1), null as DateOnly?), (AlbertaRules.Pack2021.Province, AlbertaRules.Pack2021.EffectiveFrom, AlbertaRules.Pack2021.EffectiveTo));
    }

    [Fact]
    public void DaycareGroups_CoverEveryAge_FromBirth_WithoutAGapOrAnOverlap()
    {
        var rules = DayCare.Select(Rule).ToList();

        Assert.Equal(0, rules[0].MinAgeMonths);
        Assert.Equal(rules.Skip(1).Select(r => r.MinAgeMonths), rules.SkipLast(1).Select(r => r.MaxAgeMonths));
    }

    [Fact]
    public void ARoomOverItsMaximumGroup_Warns_InASentenceThatFitsAnAge()
    {
        Assert.Equal(
            ["The capacity of 14 is more than the maximum of 12 for a group aged 19 months to under 3 years."],
            RoomCheck.Warnings(14, Rule(AgeGroup.DayCare19MonthsTo2Years)));
        Assert.Equal(
            ["The capacity of 31 is more than the maximum of 30 for an out-of-school care group."],
            RoomCheck.Warnings(31, Rule(AgeGroup.OutOfSchoolCare)));
        Assert.Equal(
            ["La capacité de 14 dépasse le maximum de 12 pour un groupe de 19 mois à moins de 3 ans."],
            Languages.In(Languages.French, () => RoomCheck.Warnings(14, Rule(AgeGroup.DayCare19MonthsTo2Years))));
        Assert.Empty(RoomCheck.Warnings(12, Rule(AgeGroup.DayCare19MonthsTo2Years)));
    }

    [Fact]
    public void PreschoolCare_HasNoMaximumGroup_SoNoCapacityWarns_AndNoRoomIsOver()
    {
        Assert.Empty(RoomCheck.Warnings(48, Rule(AgeGroup.PreschoolCare3YearsAndOlder)));

        var verdict = Room(AgeGroup.PreschoolCare3YearsAndOlder, children: 48, ageMonths: 40, staff: 4);
        Assert.Equal((RoomState.AtTheLimit, 4, null), (verdict.State, verdict.StaffRequired, verdict.MaxGroupSize));
        Assert.Empty(verdict.Findings);
        Assert.Equal(RoomState.Ok, Room(AgeGroup.PreschoolCare3YearsAndOlder, children: 47, ageMonths: 40, staff: 4).State);
    }

    [Fact]
    public void ARoomOverItsMaximumGroup_IsABreach()
    {
        var verdict = Room(AgeGroup.DayCare3Years, children: 17, ageMonths: 40, staff: 3);

        Assert.Equal(RoomState.Over, verdict.State);
        Assert.Contains(verdict.Findings, f => f.Rule == "R2" && f.Message == "Room has 17 children; a group aged 3 to under 4 years may have at most 16.");
    }

    // S. 28(1): two staff once 7 or more children are there. Ontario counts infants apart; Alberta counts every child together.
    [Theory]
    [InlineData(3, 3, 1)]
    [InlineData(3, 4, 2)]
    [InlineData(6, 0, 1)]
    [InlineData(7, 0, 2)]
    [InlineData(0, 7, 2)]
    [InlineData(0, 0, 0)]
    public void TwoAdults_FromSevenChildren_CountingInfantsWithEveryone(int infants, int others, int required) =>
        Assert.Equal(required, RatioGuard.CheckPremises(infants, others, adultsPresent: 2, Alberta).AdultsRequired);

    [Fact]
    public void EveryAgeGroup_IsNamed_InEveryForm_InBothLanguages()
    {
        foreach (var language in new[] { Languages.English, Languages.French })
        {
            var names = Languages.In(language, () => Enum.GetValues<AgeGroup>().Select(g => (AgeGroupNames.Describe(g), AgeGroupNames.Group(g), AgeGroupNames.Title(g))).ToList());
            Assert.Equal(names.Count, names.Select(n => n.Item1).Distinct().Count());
            Assert.Equal(names.Count, names.Select(n => n.Item2).Distinct().Count());
        }
        Assert.Equal("Infants under 12 months", AgeGroupNames.Title(AgeGroup.InfantUnder12Months));
        Assert.Equal("Garde parascolaire", Languages.In(Languages.French, () => AgeGroupNames.Program(CareProgram.OutOfSchoolCare)));
        Assert.Equal(["Daycare", "Out-of-school care", "Preschool care"], Enum.GetValues<CareProgram>().Select(AgeGroupNames.Program));
    }

    [Fact]
    public void Infants_AreTheGroupsForInfants_InBothProvinces() =>
        Assert.Equal(
            [AgeGroup.Infant, AgeGroup.InfantUnder12Months, AgeGroup.Infant12To18Months],
            Enum.GetValues<AgeGroup>().Where(AgeGroups.IsInfant));

    [Fact]
    public void OntariosGroups_HaveNoProgram_AndAlbertasEachHaveOne()
    {
        Assert.All(OntarioRules.Ratios2015, r => Assert.Null(AgeGroups.ProgramOf(r.AgeGroup)));
        Assert.Equal(
            [.. Enumerable.Repeat(CareProgram.DayCare, 5), CareProgram.OutOfSchoolCare, CareProgram.PreschoolCare, CareProgram.PreschoolCare],
            AlbertaRules.Ratios2021.Select(r => AgeGroups.ProgramOf(r.AgeGroup)!.Value));
    }

    private static RoomVerdict Room(AgeGroup ageGroup, int children, int ageMonths, int staff) =>
        RatioGuard.Check(
            new RoomNow(
                "Room", ageGroup, 60,
                [.. Enumerable.Range(1, children).Select(i => new ChildInRoom($"Child {i}", ageMonths))],
                [.. Enumerable.Range(1, staff).Select(i => new AdultInRoom($"Staff {i}", AdultKind.Employee, i == 1))],
                new TimeOnly(10, 0), new ProgramDay(new TimeOnly(7, 0), new TimeOnly(18, 0))),
            Alberta);
}
