using Alaga.Data;
using Alaga.Data.Entities;
using Alaga.Data.Rules;
using Microsoft.EntityFrameworkCore;

namespace Alaga.UnitTests;

/// <summary>
/// Milestone 0.3, task 1: rooms, Ontario's rule pack and the room checks. Builds the model only;
/// no database is opened.
/// </summary>
public class RoomsAndRatiosModelTests
{
    private static AlagaDbContext CreateContext() => new DesignTimeDbContextFactory().CreateDbContext([]);

    private static RatioRule Ontario(AgeGroup ageGroup) => OntarioRules.Ratios2015.Single(r => r.AgeGroup == ageGroup);

    [Theory]
    [InlineData(typeof(Room), "Rooms")]
    [InlineData(typeof(RulePack), "RulePacks")]
    [InlineData(typeof(RatioRule), "RatioRules")]
    public void Model_HasTable(Type entity, string table)
    {
        using var db = CreateContext();

        Assert.Equal(table, db.Model.FindEntityType(entity)?.GetTableName());
    }

    // O. Reg. 137/15, Schedule 1, as the product plan lists it.
    [Theory]
    [InlineData(AgeGroup.Infant, "3:10", 10, 0, 18)]
    [InlineData(AgeGroup.Toddler, "1:5", 15, 18, 30)]
    [InlineData(AgeGroup.Preschool, "1:8", 24, 30, 72)]
    [InlineData(AgeGroup.Kindergarten, "1:13", 26, 44, 84)]
    [InlineData(AgeGroup.PrimaryJuniorSchoolAge, "1:15", 30, 68, 156)]
    [InlineData(AgeGroup.JuniorSchoolAge, "1:20", 20, 108, 156)]
    public void OntarioPack_MatchesScheduleOne(AgeGroup ageGroup, string ratio, int maxGroup, int minMonths, int maxMonths)
    {
        var rule = Ontario(ageGroup);

        Assert.Equal(ratio, rule.RatioText);
        Assert.Equal(maxGroup, rule.MaxGroupSize);
        Assert.Equal(minMonths, rule.MinAgeMonths);
        Assert.Equal(maxMonths, rule.MaxAgeMonths);
        Assert.Equal(OntarioRules.Pack2015Id, rule.RulePackId);
    }

    /// <summary>Audit H2: Schedule 1, column 4 is the share of staff who must be qualified.</summary>
    [Theory]
    [InlineData(AgeGroup.Infant, "1 of 3 staff")]
    [InlineData(AgeGroup.Toddler, "1 of 3 staff")]
    [InlineData(AgeGroup.Preschool, "2 of 3 staff")]
    [InlineData(AgeGroup.Kindergarten, "1 of 2 staff")]
    [InlineData(AgeGroup.PrimaryJuniorSchoolAge, "1 of 2 staff")]
    [InlineData(AgeGroup.JuniorSchoolAge, "1 of 1 staff")]
    public void OntarioPack_QualifiedStaff_IsAShareOfAllStaff(AgeGroup ageGroup, string share)
    {
        var rule = Ontario(ageGroup);

        Assert.Equal(share, rule.QualifiedStaffText);
        Assert.InRange(rule.QualifiedStaff, 1, rule.QualifiedStaffOf);
    }

    [Fact]
    public void PreschoolShare_AgreesWithTheLicensingManual()
    {
        // Licensing manual, Part 3.2: a preschool group of 17 or more needs two qualified staff.
        // 17 children at 1:8 need 3 staff, and 2 of every 3 of them must be qualified.
        var rule = Ontario(AgeGroup.Preschool);
        var staff = (int)Math.Ceiling(17.0 * rule.Staff / rule.Children);

        Assert.Equal(3, staff);
        Assert.Equal(2, staff * rule.QualifiedStaff / rule.QualifiedStaffOf);
    }

    [Fact]
    public void OntarioPack_HasOneRulePerAgeGroup_WithDistinctIds()
    {
        // Schedule 1's six. Alaga's list of age groups also has other provinces' (AlbertaRulesTests).
        Assert.Equal(
            [AgeGroup.Infant, AgeGroup.Toddler, AgeGroup.Preschool, AgeGroup.Kindergarten, AgeGroup.PrimaryJuniorSchoolAge, AgeGroup.JuniorSchoolAge],
            OntarioRules.Ratios2015.Select(r => r.AgeGroup).Order());
        Assert.Equal(OntarioRules.Ratios2015.Count, OntarioRules.Ratios2015.Select(r => r.Id).Append(OntarioRules.Pack2015Id).Distinct().Count() - 1);
        Assert.Equal(Provinces.Ontario, OntarioRules.Pack2015.Province);
        Assert.Null(OntarioRules.Pack2015.EffectiveTo);
    }

    [Fact]
    public void ToddlerRoom_OverMaxGroup_Warns()
    {
        var warnings = RoomCheck.Warnings(20, Ontario(AgeGroup.Toddler));

        Assert.Equal(["The capacity of 20 is more than the maximum group of 15 for toddler rooms."], warnings);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(15)]
    public void ToddlerRoom_AtOrUnderMaxGroup_HasNoWarnings(int capacity)
    {
        Assert.Empty(RoomCheck.Warnings(capacity, Ontario(AgeGroup.Toddler)));
    }

    [Fact]
    public void EveryAgeGroup_HasAName()
    {
        Assert.All(Enum.GetValues<AgeGroup>(), g => Assert.False(string.IsNullOrWhiteSpace(AgeGroupNames.Describe(g))));
    }

    [Theory]
    [InlineData(typeof(Room), nameof(Room.AgeGroup))]
    [InlineData(typeof(RatioRule), nameof(RatioRule.AgeGroup))]
    public void AgeGroup_IsStoredByName(Type entity, string property)
    {
        using var db = CreateContext();

        Assert.Equal(typeof(string), db.Model.FindEntityType(entity)!.FindProperty(property)!.GetProviderClrType());
    }

    [Fact]
    public void Room_CentreMustBelongToItsOrganisation()
    {
        using var db = CreateContext();

        var toCentre = db.Model.FindEntityType(typeof(Room))!
            .GetForeignKeys()
            .Single(fk => fk.PrincipalEntityType.ClrType == typeof(Centre));

        Assert.Equal([nameof(Room.OrganisationId), nameof(Room.CentreId)], toCentre.Properties.Select(p => p.Name));
        Assert.Equal([nameof(Centre.OrganisationId), nameof(Centre.Id)], toCentre.PrincipalKey.Properties.Select(p => p.Name));
    }

    [Fact]
    public void NewCentre_DefaultsToOntario()
    {
        Assert.Equal("ON", new Centre { Name = "Any" }.Province);
    }
}
